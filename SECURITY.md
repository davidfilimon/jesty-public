# Security Policy

## Reporting a vulnerability

Please report security issues privately through GitHub's **Report a vulnerability**
button in the Security tab of this repository:

<https://github.com/davidfilimon/jesty-public/security/advisories/new>

Do not open a public issue for vulnerabilities. Please include the affected component
(server, web UI, desktop, iOS or Android), the version or commit, steps to reproduce
and the impact you expect.

Security fixes land on `main` and are included in the next release tag.

## Supported versions

Jesty is developed on `main`; the latest `v*` release is the supported version for
each client and for the server.

## Scope

In scope: the server API, web UI, Tauri desktop shell, iOS and Android clients, the
installer/update scripts, Docker image and release workflows.

Out of scope: vulnerabilities in third-party services (Deezer, LRCLIB, Radio Browser)
and operator misconfiguration such as exposing the server without HTTPS or
authentication.
