#!/usr/bin/env python3
"""Idle-sleep HTTP proxy for Chatterbox TTS servers.

Answers health checks (/health, /api/model-info, /v1/models) with 200 OK
without importing PyTorch or touching CUDA so laptop GPUs with NVIDIA
Runtime D3 can stay powered off at 0 W (suspended) while idle, and CPU-only
installs do not hold gigabytes of RAM between breaks.

On the first synthesis request, spawns the real Chatterbox server on a local
port, waits for it to accept HTTP requests, forwards traffic, and terminates
the worker after IDLE_TIMEOUT_SECONDS of inactivity (set 0 to keep it warm).

Works with both the default ghcr.io/doguitar/chatterbox-tts-openai image
(default worker: `python3 /app/server.py` with TTS_HOST=127.0.0.1 and
TTS_PORT=WORKER_PORT) and devnen/Chatterbox-TTS-Server via WORKER_CMD
(e.g. `uvicorn server:app --host 127.0.0.1 --port 8005`).
"""

import http.client
import http.server
import json
import os
import shlex
import signal
import subprocess
import sys
import threading
import time

LISTEN_PORT = int(os.environ.get("PROXY_PORT") or os.environ.get("TTS_PORT") or "8004")
WORKER_PORT = int(os.environ.get("WORKER_PORT") or str(LISTEN_PORT + 1))
IDLE_TIMEOUT = int(os.environ.get("IDLE_TIMEOUT_SECONDS", "300"))
# Kept below Jesty's 90s default RadioDj__TimeoutSeconds so a stalled startup
# surfaces cleanly instead of outliving the client request.
STARTUP_TIMEOUT = int(os.environ.get("WORKER_STARTUP_TIMEOUT", "75"))
REQUEST_TIMEOUT = int(os.environ.get("WORKER_REQUEST_TIMEOUT", "180"))
WORKER_CMD = os.environ.get("WORKER_CMD", "").strip()
WORKER_CWD = os.environ.get("WORKER_CWD", "/app")
DEFAULT_MODEL = os.environ.get("TTS_MODEL_NAME") or os.environ.get("TTS_VARIANT") or "tts-1"
DEFAULT_DEVICE = os.environ.get("TTS_DEVICE", "cpu")

state_lock = threading.Lock()
start_lock = threading.Lock()
worker = None
active_requests = 0
last_activity = time.monotonic()

HOP_BY_HOP = {
    "connection", "keep-alive", "proxy-authenticate", "proxy-authorization",
    "te", "trailers", "transfer-encoding", "upgrade", "host",
}


def log(msg: str) -> None:
    print(f"[idle-proxy] {msg}", flush=True)


def build_worker_launch() -> tuple[list[str], dict[str, str]]:
    env = os.environ.copy()
    env["TTS_HOST"] = "127.0.0.1"
    env["TTS_PORT"] = str(WORKER_PORT)
    env["PORT"] = str(WORKER_PORT)
    if WORKER_CMD:
        cmd = shlex.split(WORKER_CMD)
    else:
        cmd = ["python3", "/app/server.py"]
    return cmd, env


def stop_worker(reason: str) -> None:
    global worker
    with state_lock:
        proc = worker
        worker = None
    if proc is None:
        return
    log(f"Stopping Chatterbox worker ({reason})...")
    try:
        proc.terminate()
        proc.wait(timeout=12)
    except subprocess.TimeoutExpired:
        proc.kill()
        proc.wait()
    except Exception:
        pass
    log("Chatterbox worker stopped; GPU/RAM released.")


def worker_ready() -> bool:
    for path in ("/health", "/api/model-info", "/v1/models"):
        conn = None
        try:
            conn = http.client.HTTPConnection("127.0.0.1", WORKER_PORT, timeout=2)
            conn.request("GET", path)
            resp = conn.getresponse()
            resp.read()
            if resp.status == 200:
                return True
        except Exception:
            return False
        finally:
            if conn is not None:
                try:
                    conn.close()
                except Exception:
                    pass
    return False


def ensure_worker() -> bool:
    global worker, last_activity
    with state_lock:
        if worker is not None and worker.poll() is None:
            last_activity = time.monotonic()
            return True

    with start_lock:
        with state_lock:
            if worker is not None and worker.poll() is None:
                last_activity = time.monotonic()
                return True
            cmd, env = build_worker_launch()
            log(f"Waking Chatterbox worker ({' '.join(cmd)})...")
            proc = subprocess.Popen(cmd, cwd=WORKER_CWD, env=env)
            worker = proc

        deadline = time.monotonic() + STARTUP_TIMEOUT
        while time.monotonic() < deadline:
            if proc.poll() is not None:
                log(f"Worker exited prematurely with code {proc.returncode}")
                with state_lock:
                    if worker is proc:
                        worker = None
                return False
            if worker_ready():
                with state_lock:
                    last_activity = time.monotonic()
                log("Chatterbox worker is ready.")
                return True
            time.sleep(0.5)

        log(f"Timed out waiting {STARTUP_TIMEOUT}s for Chatterbox worker to start.")
        stop_worker("startup timeout")
        return False


def reaper_loop() -> None:
    while True:
        time.sleep(10)
        if IDLE_TIMEOUT <= 0:
            continue
        should_stop = False
        with state_lock:
            if (
                worker is not None
                and active_requests == 0
                and (time.monotonic() - last_activity) >= IDLE_TIMEOUT
            ):
                should_stop = True
        if should_stop:
            stop_worker(f"idle for {IDLE_TIMEOUT}s")


def read_request_body(handler: http.server.BaseHTTPRequestHandler) -> bytes:
    te = (handler.headers.get("Transfer-Encoding") or "").lower()
    if "chunked" in te:
        chunks = []
        while True:
            line = handler.rfile.readline().strip()
            if not line:
                break
            size = int(line.split(b";", 1)[0], 16)
            if size == 0:
                handler.rfile.readline()
                break
            chunks.append(handler.rfile.read(size))
            handler.rfile.readline()
        return b"".join(chunks)
    length = int(handler.headers.get("Content-Length") or "0")
    return handler.rfile.read(length) if length > 0 else b""


class ProxyHandler(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, fmt, *args):
        pass

    def send_json(self, code: int, payload: dict) -> None:
        data = json.dumps(payload).encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def handle_all(self) -> None:
        global active_requests, last_activity
        path_only = self.path.split("?", 1)[0]

        if self.command == "GET" and path_only in ("/health", "/api/model-info", "/v1/models"):
            with state_lock:
                awake = worker is not None and worker.poll() is None
            if path_only == "/health":
                self.send_json(200, {"status": "ok", "awake": awake})
            elif path_only == "/v1/models":
                self.send_json(200, {"object": "list", "data": [{"id": DEFAULT_MODEL, "object": "model"}]})
            else:
                self.send_json(200, {
                    "loaded": True,
                    "type": "turbo",
                    "device": DEFAULT_DEVICE,
                    "awake": awake,
                })
            return

        body = read_request_body(self)
        with state_lock:
            active_requests += 1
            last_activity = time.monotonic()

        try:
            if not ensure_worker():
                self.send_json(503, {"detail": "Chatterbox worker failed to start"})
                return

            fwd_headers = {
                k: v for k, v in self.headers.items()
                if k.lower() not in HOP_BY_HOP
            }
            fwd_headers["Content-Length"] = str(len(body))
            fwd_headers["Host"] = f"127.0.0.1:{WORKER_PORT}"

            conn = http.client.HTTPConnection("127.0.0.1", WORKER_PORT, timeout=REQUEST_TIMEOUT)
            try:
                conn.request(self.command, self.path, body=body, headers=fwd_headers)
                resp = conn.getresponse()
                resp_body = resp.read()
                self.send_response(resp.status)
                for k, v in resp.getheaders():
                    if k.lower() not in HOP_BY_HOP and k.lower() != "content-length":
                        self.send_header(k, v)
                self.send_header("Content-Length", str(len(resp_body)))
                self.end_headers()
                self.wfile.write(resp_body)
            finally:
                conn.close()
        except Exception as exc:
            log(f"Proxy error on {self.command} {self.path}: {exc}")
            self.send_json(502, {"detail": str(exc)})
        finally:
            with state_lock:
                active_requests -= 1
                last_activity = time.monotonic()

    do_GET = handle_all
    do_POST = handle_all
    do_PUT = handle_all
    do_DELETE = handle_all


def main() -> None:
    def on_signal(signum, frame):
        stop_worker(f"signal {signum}")
        sys.exit(0)

    signal.signal(signal.SIGTERM, on_signal)
    signal.signal(signal.SIGINT, on_signal)

    threading.Thread(target=reaper_loop, daemon=True).start()
    server = http.server.ThreadingHTTPServer(("0.0.0.0", LISTEN_PORT), ProxyHandler)
    sleep_note = f"idle sleep after {IDLE_TIMEOUT}s" if IDLE_TIMEOUT > 0 else "idle sleep disabled"
    log(f"Listening on :{LISTEN_PORT} ({sleep_note}; worker starts on demand).")
    server.serve_forever()


if __name__ == "__main__":
    main()
