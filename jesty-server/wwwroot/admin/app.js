/* Jesty Server admin panel. Plain JavaScript, served by the API itself. */

const TOKENS_KEY = 'jesty.admin.tokens';
const THEME_KEY = 'jesty-theme';
const numberFormat = new Intl.NumberFormat();

function applyTheme(theme) {
  const resolved = theme === 'light' ? 'light' : 'dark';
  document.documentElement.dataset.theme = resolved;
  const toggle = document.querySelector('#theme-toggle');
  if (toggle) {
    const label = resolved === 'dark' ? 'Switch to light mode' : 'Switch to dark mode';
    toggle.setAttribute('aria-label', label);
    toggle.setAttribute('title', label);
  }
}

function initTheme() {
  let saved = 'dark';
  try {
    saved = localStorage.getItem(THEME_KEY) === 'light' ? 'light' : 'dark';
  } catch {
    /* private mode */
  }
  applyTheme(saved);
  const toggle = document.querySelector('#theme-toggle');
  if (toggle) {
    toggle.addEventListener('click', () => {
      const next = document.documentElement.dataset.theme === 'light' ? 'dark' : 'light';
      applyTheme(next);
      try {
        localStorage.setItem(THEME_KEY, next);
      } catch {
        /* ignore */
      }
      if (state.stats && state.page === 'overview') {
        renderStats(state.stats);
      }
    });
  }
}

initTheme();

const state = {
  tokens: loadTokens(),
  setup: null,
  page: 'overview',
  stats: null,
  statsTimer: 0,
  setupTimer: 0,
  logsTimer: 0,
  syncTimer: 0,
  syncQrUrl: '',
  syncPlans: new Map(),
  logLines: [],
  commandHistory: [],
  historyIndex: 0,
  forms: []
};

const $ = (selector, root = document) => root.querySelector(selector);
const $$ = (selector, root = document) => Array.from(root.querySelectorAll(selector));

/* ---------------------------------------------------------------- API ---- */

function loadTokens() {
  try {
    const raw = localStorage.getItem(TOKENS_KEY);
    return raw ? JSON.parse(raw) : null;
  } catch {
    return null;
  }
}

function saveTokens() {
  if (state.tokens) {
    localStorage.setItem(TOKENS_KEY, JSON.stringify(state.tokens));
  } else {
    localStorage.removeItem(TOKENS_KEY);
  }
}

async function api(path, options = {}) {
  const headers = { ...(options.headers || {}) };
  if (options.body) {
    headers['Content-Type'] = 'application/json';
  }
  if (state.tokens?.accessToken) {
    headers.Authorization = `Bearer ${state.tokens.accessToken}`;
  }

  let response;
  try {
    response = await fetch(path, { ...options, headers });
  } catch (cause) {
    throw new Error('Could not reach the server. Check that it is running and reload this page.');
  }

  if (response.status === 401 && state.tokens?.refreshToken && !options._retried) {
    if (await refreshTokens()) {
      return api(path, { ...options, _retried: true });
    }
    return Promise.reject(new Error('Your session expired. Sign in again.'));
  }

  if (!response.ok) {
    let message = `Request failed (${response.status}).`;
    try {
      const body = await response.json();
      message = body.error || body.detail || body.title || message;
    } catch {
      /* not JSON */
    }
    const error = new Error(message);
    error.status = response.status;
    throw error;
  }

  if (response.status === 204) {
    return null;
  }
  return response.json();
}

async function refreshTokens() {
  try {
    const response = await fetch('/api/auth/refresh', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ refreshToken: state.tokens.refreshToken })
    });
    if (!response.ok) {
      signOut(false);
      return false;
    }
    state.tokens = await response.json();
    saveTokens();
    return true;
  } catch {
    signOut(false);
    return false;
  }
}

async function loadSetupState() {
  let setup = await api('/api/setup/state');
  if (!setup.needsSetup && !setup.network && state.tokens?.refreshToken) {
    if (await refreshTokens()) {
      setup = await api('/api/setup/state');
    }
  }
  return setup;
}

/* ----------------------------------------------------------- Bootstrap --- */

function show(id) {
  for (const section of ['boot', 'fatal', 'login', 'setup', 'app']) {
    qs(`#${section}`).hidden = section !== id;
  }
}

function qs(selector, root = document) {
  return $(selector, root);
}

function setPill(text, kind = 'muted') {
  const pill = qs('#status-pill');
  pill.textContent = text;
  pill.className = `pill pill--${kind}`;
}

async function boot() {
  show('boot');
  setPill('Connecting…', 'muted');
  try {
    state.setup = await loadSetupState();
  } catch (error) {
    qs('#fatal-message').textContent = error.message;
    show('fatal');
    setPill('Offline', 'error');
    return;
  }

  if (state.setup.needsSetup) {
    showFirstRun();
    return;
  }

  if (state.setup.authenticationEnabled === false) {
    showApp();
    return;
  }

  if (!state.tokens) {
    showLogin();
    return;
  }

  if (!state.setup.network) {
    state.tokens = null;
    saveTokens();
    showLogin('That account is not an administrator.');
    return;
  }

  showApp();
}

function showLogin(message = '') {
  show('login');
  qs('#tabs').hidden = true;
  qs('#signout').hidden = true;
  setPill('Signed out', 'muted');
  const error = qs('#login-error');
  error.hidden = !message;
  error.textContent = message;
}

qs('#login-form').addEventListener('submit', async (event) => {
  event.preventDefault();
  const form = event.currentTarget;
  const button = $('button[type=submit]', form);
  const error = qs('#login-error');
  error.hidden = true;
  button.disabled = true;
  button.textContent = 'Signing in…';

  try {
    state.tokens = await api('/api/auth/login', {
      method: 'POST',
      body: JSON.stringify({
        username: form.username.value.trim(),
        password: form.password.value
      })
    });
    saveTokens();
    state.setup = await loadSetupState();
    if (!state.setup.network) {
      state.tokens = null;
      saveTokens();
      showLogin('That account is not an administrator.');
      return;
    }
    showApp();
  } catch (caught) {
    error.hidden = false;
    error.textContent = caught.message;
  } finally {
    button.disabled = false;
    button.textContent = 'Sign in';
  }
});

qs('#signout').addEventListener('click', () => signOut(true));

function signOut(revoke) {
  if (revoke && state.tokens?.refreshToken) {
    fetch('/api/auth/logout', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ refreshToken: state.tokens.refreshToken })
    }).catch(() => {});
  }
  state.tokens = null;
  saveTokens();
  stopTimers();
  showLogin();
}

qs('#fatal-retry').addEventListener('click', () => boot());
qs('#setup-continue').addEventListener('click', () => {
  state.setup = { ...state.setup, needsSetup: false };
  showApp();
});

/* --------------------------------------------------------- First run ---- */

function showFirstRun() {
  show('setup');
  qs('#tabs').hidden = true;
  qs('#signout').hidden = true;
  setPill('First run', 'warn');
  qs('#setup-admin').hidden = false;
  qs('#setup-library').hidden = false;
  qs('#setup-network').hidden = true;
  qs('#setup-done').hidden = true;
  void setupLibraryForm.load();
}

/* ------------------------------------------------------ Library folder --- */

function mountLibraryForm({ form, path, hint, error, notice, defaultButton, summary }) {
  const formNode = qs(form);
  const input = qs(path);
  const hintNode = hint ? qs(hint) : null;
  const errorNode = qs(error);
  const noticeNode = qs(notice);
  const defaultNode = defaultButton ? qs(defaultButton) : null;
  const summaryNode = summary ? qs(summary) : null;

  function paint(info) {
    input.value = info.path || '';
    input.placeholder = info.defaultPath || 'music';
    if (hintNode) {
      hintNode.textContent = info.defaultPath ? `Default: ${info.defaultPath}` : '';
    }
    if (summaryNode) {
      summaryNode.hidden = false;
      summaryNode.textContent = `Songs will be stored in ${info.path}`;
    }
  }

  async function load() {
    hide(errorNode);
    try {
      paint(await api('/api/setup/library'));
    } catch (caught) {
      showNotice(errorNode, caught.message, 'error');
    }
  }

  if (defaultNode) {
    defaultNode.addEventListener('click', () => {
      if (input.placeholder) input.value = input.placeholder;
    });
  }

  formNode.addEventListener('submit', async (event) => {
    event.preventDefault();
    hide(errorNode);
    hide(noticeNode);
    const button = $('button[type=submit]', formNode);
    button.disabled = true;
    try {
      const info = await api('/api/setup/library', {
        method: 'PUT',
        body: JSON.stringify({ path: input.value.trim() })
      });
      paint(info);
      showNotice(noticeNode, 'New imports and syncs will be saved in that folder.', 'notice');
    } catch (caught) {
      showNotice(errorNode, caught.message, 'error');
    } finally {
      button.disabled = false;
    }
  });

  return { load };
}

const setupLibraryForm = mountLibraryForm({
  form: '#setup-library-form',
  path: '#setup-library-path',
  hint: '#setup-library-hint',
  error: '#setup-library-error',
  notice: '#setup-library-notice',
  defaultButton: '#setup-library-default',
  summary: '#setup-library-summary'
});

const appLibraryForm = mountLibraryForm({
  form: '#app-library-form',
  path: '#app-library-path',
  hint: '#app-library-hint',
  error: '#app-library-error',
  notice: '#app-library-notice',
  defaultButton: '#app-library-default'
});

qs('#setup-admin-form').addEventListener('submit', async (event) => {
  event.preventDefault();
  const form = event.currentTarget;
  const button = $('button[type=submit]', form);
  const error = qs('#setup-admin-error');
  error.hidden = true;
  button.disabled = true;
  button.textContent = 'Creating…';

  try {
    state.tokens = await api('/api/auth/register', {
      method: 'POST',
      body: JSON.stringify({
        username: form.username.value.trim(),
        email: form.email.value.trim(),
        password: form.password.value
      })
    });
    saveTokens();
    state.setup = await loadSetupState();
    qs('#setup-admin').hidden = true;
    qs('#setup-network').hidden = false;
    state.forms = [];
    mountNetworkForm(qs('#setup-network .network-form-host'));
    qs('#setup-done').hidden = false;
    setPill('Admin created', 'ok');
  } catch (caught) {
    error.hidden = false;
    error.textContent = caught.message;
  } finally {
    button.disabled = false;
    button.textContent = 'Create administrator';
  }
});

/* ------------------------------------------------------------ Network ---- */

function mountNetworkForm(host) {
  host.innerHTML = '';
  const template = qs('#network-template');
  host.appendChild(template.content.cloneNode(true));
  const form = $('.network-form', host);
  state.forms.push(form);
  fillNetworkForm(form);
  wireNetworkForm(form);
  return form;
}

function fillNetworkForm(form) {
  const network = state.setup?.network || {};
  const mode = network.mode || 'lan';
  $$('input[name=mode]', form).forEach((input) => {
    input.checked = input.value === mode;
  });
  $('[name=port]', form).value = network.port || 5080;
  $('[name=publicHostname]', form).value = network.publicHostname || '';
  const providerAuto = state.setup?.tailscale || {};
  let provider = network.tunnelProvider || 'cloudflare';
  // If Tailscale is installed and logged in but Cloudflare never got a token,
  // default the form to the tunnel that is actually ready to use.
  if (
    provider === 'cloudflare' &&
    !network.tunnelConfigured &&
    providerAuto.installed &&
    providerAuto.loggedIn
  ) {
    provider = 'tailscale';
  }
  $('[name=tunnelProvider]', form).value = provider;
  $('[name=tailscaleMode]', form).value = network.tailscaleMode || 'funnel';
  $('[name=tailscaleHostname]', form).value = network.tailscaleHostname || '';
  const token = $('[name=tunnelToken]', form);
  token.value = '';
  token.placeholder =
    provider === 'cloudflare' && network.tunnelConfigured ? 'Saved token — leave blank to keep' : 'eyJhIjoi…';
  $('.tunnel-clear', form).hidden = !(provider === 'cloudflare' && network.tunnelConfigured);
  const authKey = $('[name=tailscaleAuthKey]', form);
  authKey.value = '';
  authKey.placeholder =
    provider === 'tailscale' && network.tunnelConfigured ? 'Saved auth key — leave blank to keep' : 'tskey-auth-…';
  $('.tailscale-clear', form).hidden = !(provider === 'tailscale' && network.tunnelConfigured);
  renderTunnel(form);
  syncMode(form);
  const notice = $('[data-network-notice]', form);
  if (state.setup?.restartRequired) {
    showNotice(notice, 'Saved. Restart the server to apply the new port or mode.', 'notice');
  } else {
    hide(notice);
  }
  hide($('[data-network-error]', form));
}

function wireNetworkForm(form) {
  $$('input[name=mode]', form).forEach((input) => {
    input.addEventListener('change', () => syncMode(form));
  });
  $('[name=tunnelProvider]', form).addEventListener('change', () => syncMode(form));
  $('[name=tailscaleMode]', form).addEventListener('change', () => syncMode(form));

  form.addEventListener('submit', async (event) => {
    event.preventDefault();
    await saveNetwork(form);
  });

  $('.tunnel-start', form).addEventListener('click', () => tunnelAction(form, 'start'));
  $('.tunnel-stop', form).addEventListener('click', () => tunnelAction(form, 'stop'));
  $('.tunnel-clear', form).addEventListener('click', async () => {
    await saveNetwork(form, { tunnelToken: '' });
  });
  $('.tailscale-clear', form).addEventListener('click', async () => {
    await saveNetwork(form, { tailscaleAuthKey: '' });
  });
}

function syncMode(form) {
  const mode = $('input[name=mode]:checked', form)?.value || 'lan';
  const provider = $('[name=tunnelProvider]', form).value || 'cloudflare';
  $$('.mode-card', form).forEach((card) => {
    card.classList.toggle('is-selected', $('input', card).checked);
  });

  $$('.provider-fields', form).forEach((block) => {
    block.hidden = block.dataset.provider !== provider;
  });

  const tunnelFields = $('.tunnel-fields', form);
  tunnelFields.hidden = mode !== 'tunnel';
  $('.tunnel-start', form).hidden = mode !== 'tunnel';
  $('.tunnel-stop', form).hidden = mode !== 'tunnel';

  const network = state.setup?.network || {};
  const tailscale = state.setup?.tailscale || {};
  const tailscaleMode = $('[name=tailscaleMode]', form).value || 'funnel';
  const notice = $('[data-network-notice]', form);
  if (mode === 'public' && state.setup && !state.setup.hasPublicAddress) {
    showNotice(
      notice,
      'This machine has no public IPv4 address. Public mode only works with port forwarding from your router, and many ISPs use CGNAT where it cannot work at all — use a tunnel instead.',
      'notice'
    );
  } else if (mode === 'tunnel' && provider === 'tailscale') {
    if (tailscale.installed === false) {
      showNotice(
        notice,
        'Tailscale is not installed on this machine. Install it with curl -fsSL https://tailscale.com/install.sh | sh and run sudo tailscale up, or set Tailscale:Binary.',
        'notice'
      );
    } else if (!tailscale.loggedIn && !network.tunnelConfigured) {
      showNotice(
        notice,
        'Tailscale is not logged in. Run sudo tailscale up on the server, or paste an auth key below and save.',
        'notice'
      );
    } else if (tailscaleMode === 'funnel') {
      showNotice(
        notice,
        `Funnel publishes this server on the public internet at ${tailscale.url || 'https://<machine>.<tailnet>.ts.net/'}. HTTPS certificates and Funnel must be enabled for your tailnet.`,
        'notice'
      );
    } else {
      showNotice(
        notice,
        'Serve keeps this server private: only devices signed in to your tailnet can reach it.',
        'notice'
      );
    }
  } else if (mode === 'tunnel' && !network.tunnelConfigured) {
    showNotice(notice, 'Paste a tunnel token and save, then start the tunnel.', 'notice');
  } else if (state.setup?.restartRequired) {
    showNotice(notice, 'Saved. Restart the server to apply the new port or mode.', 'notice');
  } else {
    hide(notice);
  }
}

function networkBody(form, overrides = {}) {
  const mode = $('input[name=mode]:checked', form)?.value || 'lan';
  const port = Number($('[name=port]', form).value) || 5080;
  const publicHostname = $('[name=publicHostname]', form).value.trim();
  const token = $('[name=tunnelToken]', form).value.trim();

  const body = {
    mode,
    port,
    publicHostname: publicHostname || null,
    tunnelProvider: $('[name=tunnelProvider]', form).value || 'cloudflare',
    tailscaleMode: $('[name=tailscaleMode]', form).value || 'funnel',
    tailscaleHostname: $('[name=tailscaleHostname]', form).value.trim() || null
  };
  if (token) {
    body.tunnelToken = token;
  }
  const authKey = $('[name=tailscaleAuthKey]', form).value.trim();
  if (authKey) {
    body.tailscaleAuthKey = authKey;
  }
  if ('tunnelToken' in overrides) {
    body.tunnelToken = overrides.tunnelToken;
  }
  if ('tailscaleAuthKey' in overrides) {
    body.tailscaleAuthKey = overrides.tailscaleAuthKey;
  }
  return body;
}

async function putNetwork(form, overrides = {}) {
  await api('/api/setup/network', {
    method: 'PUT',
    body: JSON.stringify(networkBody(form, overrides))
  });
  state.setup = await loadSetupState();
}

async function saveNetwork(form, overrides = {}) {
  const button = $('button[type=submit]', form);
  const error = $('[data-network-error]', form);
  hide(error);
  hide($('[data-network-notice]', form));
  button.disabled = true;
  button.textContent = 'Saving…';

  try {
    await putNetwork(form, overrides);
    refreshAllForms();
    renderSetupPage();
    showNotice(
      $('[data-network-notice]', form),
      'Saved. Restart the server when you are ready to apply it.',
      'notice'
    );
  } catch (caught) {
    showNotice(error, caught.message, 'error');
  } finally {
    button.disabled = false;
    button.textContent = 'Save network settings';
  }
}

async function tunnelAction(form, action) {
  const error = $('[data-network-error]', form);
  hide(error);
  try {
    // Starting needs the form's provider saved first, otherwise the server would
    // start the previously saved one. Stopping must not save: an unsaved provider
    // switch would otherwise retarget the stop and leave the old process running.
    if (action === 'start') {
      await putNetwork(form);
    }
    state.setup.tunnel = await api(`/api/setup/tunnel/${action}`, { method: 'POST' });
    refreshAllForms();
    renderSetupPage();
    renderTunnelAll();
  } catch (caught) {
    showNotice(error, caught.message, 'error');
  }
}

function renderTunnel(form) {
  const tunnel = state.setup?.tunnel;
  const container = $('.tunnel-status', form);
  if (!container) return;
  if (!tunnel) {
    container.hidden = true;
    return;
  }

  container.hidden = false;
  const statePill = $('.tunnel-head .pill', container);
  statePill.textContent = tunnel.state || 'stopped';
  statePill.className = `pill ${tunnel.state === 'running' ? 'pill--ok' : tunnel.state === 'error' ? 'pill--error' : 'pill--muted'}`;
  $('[data-tunnel-state]', container).textContent =
    tunnel.publicHostname || tunnel.binaryPath || '';
  $('[data-tunnel-error]', container).textContent = tunnel.lastError || '';
  const output = $('[data-tunnel-output]', container);
  output.textContent = (tunnel.recentOutput || []).join('\n');
}

function renderTunnelAll() {
  for (const form of state.forms) {
    renderTunnel(form);
  }
}

function refreshAllForms() {
  for (const form of state.forms) {
    fillNetworkForm(form);
  }
}

function showNotice(element, message, kind) {
  element.hidden = false;
  element.textContent = message;
  element.className = kind === 'error' ? 'error' : 'notice';
}

function hide(element) {
  if (element) element.hidden = true;
}

/* -------------------------------------------------------------- Shell ---- */

$$('#tabs .tab').forEach((tab) => {
  tab.addEventListener('click', () => setPage(tab.dataset.page));
});

function showApp() {
  show('app');
  qs('#tabs').hidden = false;
  qs('#signout').hidden = state.setup?.authenticationEnabled === false;
  setPill('Online', 'ok');
  state.forms = [];
  mountNetworkForm(qs('#app .page[data-page=setup] .network-form-host'));
  renderSetupPage();
  setPage(location.hash.replace('#', '') || 'overview');
}

function setPage(page) {
  if (!['overview', 'setup', 'sync', 'console'].includes(page)) {
    page = 'overview';
  }
  state.page = page;
  history.replaceState(null, '', `#${page}`);
  $$('#tabs .tab').forEach((tab) => {
    tab.classList.toggle('is-active', tab.dataset.page === page);
  });
  $$('#app .page').forEach((section) => {
    section.hidden = section.dataset.page !== page;
  });

  stopTimers();
  if (page === 'overview') {
    void pollStats();
    state.statsTimer = window.setInterval(pollStats, 2000);
  } else if (page === 'setup') {
    void pollSetup();
    void appLibraryForm.load();
    void loadAdminRadioDj();
    state.setupTimer = window.setInterval(pollSetup, 4000);
  } else if (page === 'sync') {
    void refreshSyncPlans();
    void loadSyncLibraryPath();
    state.syncTimer = window.setInterval(pollSync, 3000);
  } else if (page === 'console') {
    void pollLogs();
    state.logsTimer = window.setInterval(pollLogs, 2000);
  }
}

function stopTimers() {
  window.clearInterval(state.statsTimer);
  window.clearInterval(state.setupTimer);
  window.clearInterval(state.logsTimer);
  window.clearInterval(state.syncTimer);
}

qs('#refresh-stats').addEventListener('click', () => pollStats());

/* ------------------------------------------------------------ Overview --- */

function canCallAdmin() {
  return Boolean(state.tokens?.accessToken) || state.setup?.authenticationEnabled === false;
}

async function pollStats() {
  if (state.page !== 'overview' || !canCallAdmin()) return;
  try {
    state.stats = await api('/api/server/stats');
    setPill('Online', 'ok');
    renderStats(state.stats);
  } catch (caught) {
    setPill(caught.status === 403 ? 'Not admin' : 'Offline', 'error');
  }
}

function renderStats(stats) {
  const process = stats.process || {};
  const library = stats.library || {};
  const requests = stats.requests || {};
  const gpu = stats.gpu || {};
  const gpuAvailable = Boolean(gpu.available);
  const disks = stats.disks || [];
  const musicDisk = disks.length > 1 ? disks[1] : disks[0];

  setCard('server', 'Running');
  setCard('uptime', `up ${formatDuration(stats.uptimeSeconds)}`);
  setCard('cpu', `${process.cpuPercent ?? 0}%`);
  setCard('threads', `${process.threads ?? 0} threads`);
  setCard('memory', `${formatNumber(process.workingSetMb)} MB`);
  setCard('gc', `${formatNumber(process.gcMb)} MB managed`);
  setCard('gpu', gpuAvailable ? `${gpu.usagePercent ?? 0}%` : 'No GPU');
  setCard('gpu-name', gpuAvailable ? gpu.name || 'Detected' : 'Not detected');
  setCard('vram', gpuAvailable ? `${formatNumber(gpu.memoryUsedMb)} MB` : '—');
  setCard(
    'vram-total',
    gpuAvailable
      ? gpu.memoryTotalMb > 0
        ? `of ${formatNumber(gpu.memoryTotalMb)} MB`
        : 'total unknown'
      : '—'
  );
  setCard('songs', numberFormat.format(library.songs ?? 0));
  setCard('playlists', `${library.playlists ?? 0} playlists`);
  setCard('online', numberFormat.format(library.online ?? 0));
  setCard('users', `${library.users ?? 0} users`);
  setCard('requests', numberFormat.format(requests.total ?? 0));
  setCard('requests-minute', `${requests.lastMinute ?? 0}/min · ${requests.errors ?? 0} server errors`);
  setCard('tunnel', stats.tunnel ? capitalize(stats.tunnel) : 'Not configured');
  const network = state.setup?.network || {};
  const tunnelProvider = stats.tunnelProvider || network.tunnelProvider || 'cloudflare';
  const providerLabel = tunnelProvider === 'tailscale' ? 'Tailscale' : 'Cloudflare tunnel';
  setCard(
    'tunnel-host',
    stats.tunnelHost ||
      network.publicHostname ||
      (stats.tunnel === 'error'
        ? 'Check setup'
        : network.tunnelConfigured
          ? providerLabel
          : 'Not configured')
  );
  setCard('disk', musicDisk ? `${formatNumber(musicDisk.freeGb)} GB free` : '—');
  setCard('disk-total', musicDisk ? `of ${formatNumber(musicDisk.totalGb)} GB at ${musicDisk.path}` : '—');

  drawChart('cpu', (stats.series?.cpu || []).map((point) => point.v), '#fa243c');
  $('[data-legend=cpu]').textContent = `${process.cpuPercent ?? 0}%`;
  drawChart('memory', (stats.series?.memoryMb || []).map((point) => point.v), '#7c9cff');
  $('[data-legend=memory]').textContent = `${formatNumber(process.workingSetMb)} MB`;
  document.querySelectorAll('[data-gpu-chart]').forEach((node) => {
    node.hidden = !gpuAvailable;
  });
  if (gpuAvailable) {
    drawChart('gpu', (stats.series?.gpu || []).map((point) => point.v), '#ff9f0a');
    $('[data-legend=gpu]').textContent = `${gpu.usagePercent ?? 0}%`;
    drawChart('vram', (stats.series?.vramMb || []).map((point) => point.v), '#bf5af2');
    $('[data-legend=vram]').textContent =
      gpu.memoryTotalMb > 0
        ? `${formatNumber(gpu.memoryUsedMb)} / ${formatNumber(gpu.memoryTotalMb)} MB`
        : `${formatNumber(gpu.memoryUsedMb)} MB`;
  }
  drawChart('requests', (requests.series || []).map((point) => point.count), '#34c759');
  $('[data-legend=requests]').textContent = `${requests.lastMinute ?? 0}/min`;

  renderDetails('library-details', [
    ['Songs', numberFormat.format(library.songs ?? 0)],
    ['Playlists', numberFormat.format(library.playlists ?? 0)],
    ['Users', numberFormat.format(library.users ?? 0)],
    ['Online now', numberFormat.format(library.online ?? 0)],
    ['Plays recorded', numberFormat.format(library.plays ?? 0)]
  ]);

  const memory = stats.system?.memory;
  const load = stats.system?.load || {};
  renderDetails('system-details', [
    ['Platform', state.setup?.platform || '—'],
    ['Architecture', state.setup?.architecture || '—'],
    ['Processor count', `${process.processorCount ?? '—'}`],
    memory
      ? ['System memory', `${formatNumber(memory.availableMb)} / ${formatNumber(memory.totalMb)} MB free`]
      : ['System memory', 'Not available'],
    ['Load average', load.one != null ? `${load.one} / ${load.five} / ${load.fifteen}` : 'Not available'],
    ['GPU', gpuAvailable ? `${gpu.name || 'Detected'} · ${gpu.usagePercent ?? 0}%` : 'Not detected'],
    ['Client errors (4xx)', numberFormat.format(requests.clientErrors ?? 0)],
    ['Tunnel', capitalize(stats.tunnel || 'stopped')]
  ]);

  renderDetails('disk-details', disks.length
    ? disks.map((disk) => [disk.path, `${formatNumber(disk.freeGb)} / ${formatNumber(disk.totalGb)} GB free`])
    : [['Storage', 'Not available']]);
}

function setCard(name, value) {
  const node = $(`[data-stat="${name}"]`);
  if (node) node.textContent = value;
}

function renderDetails(id, rows) {
  const list = qs(`#${id}`);
  list.innerHTML = '';
  for (const [label, value] of rows) {
    const row = document.createElement('div');
    const term = document.createElement('dt');
    const description = document.createElement('dd');
    term.textContent = label;
    description.textContent = value;
    row.append(term, description);
    list.appendChild(row);
  }
}

function drawChart(name, values, color) {
  const canvas = $(`[data-chart="${name}"]`);
  if (!canvas) return;
  const ratio = window.devicePixelRatio || 1;
  const width = canvas.clientWidth || 400;
  const height = canvas.clientHeight || 120;
  if (canvas.width !== Math.round(width * ratio) || canvas.height !== Math.round(height * ratio)) {
    canvas.width = Math.round(width * ratio);
    canvas.height = Math.round(height * ratio);
  }

  const context = canvas.getContext('2d');
  context.setTransform(ratio, 0, 0, ratio, 0, 0);
  context.clearRect(0, 0, width, height);

  const isLight = document.documentElement.dataset.theme === 'light';
  const gridColor = isLight ? 'rgba(0, 0, 0, 0.065)' : 'rgba(255, 255, 255, 0.06)';
  const padX = 6;
  const padTop = 10;
  const padBottom = 8;
  const plotHeight = Math.max(1, height - padTop - padBottom);

  context.strokeStyle = gridColor;
  context.lineWidth = 1;
  for (let i = 0; i < 3; i++) {
    const gy = Math.round(padTop + (plotHeight * i) / 2) + 0.5;
    context.beginPath();
    context.moveTo(padX, gy);
    context.lineTo(width - padX, gy);
    context.stroke();
  }

  if (!values.length) {
    return;
  }

  const max = Math.max(...values, 1);
  const min = Math.min(...values, 0);
  const range = max - min || 1;
  const step = (width - padX * 2) / Math.max(values.length - 1, 1);
  const points = values.map((value, index) => ({
    x: padX + index * step,
    y: padTop + plotHeight * (1 - (value - min) / range)
  }));

  function traceSmoothPath() {
    context.beginPath();
    context.moveTo(points[0].x, points[0].y);
    if (points.length === 1) {
      context.lineTo(width - padX, points[0].y);
      return;
    }
    for (let i = 1; i < points.length - 1; i++) {
      const midX = (points[i].x + points[i + 1].x) / 2;
      const midY = (points[i].y + points[i + 1].y) / 2;
      context.quadraticCurveTo(points[i].x, points[i].y, midX, midY);
    }
    const last = points[points.length - 1];
    context.lineTo(last.x, last.y);
  }

  traceSmoothPath();
  context.lineWidth = 2;
  context.strokeStyle = color;
  context.lineJoin = 'round';
  context.lineCap = 'round';
  context.stroke();

  const lastPoint = points[points.length - 1];
  const baseY = height - padBottom;
  context.lineTo(points.length === 1 ? width - padX : lastPoint.x, baseY);
  context.lineTo(points[0].x, baseY);
  context.closePath();
  const gradient = context.createLinearGradient(0, padTop, 0, baseY);
  gradient.addColorStop(0, `${color}${isLight ? '28' : '38'}`);
  gradient.addColorStop(1, `${color}00`);
  context.fillStyle = gradient;
  context.fill();

  context.beginPath();
  context.arc(lastPoint.x, lastPoint.y, 3, 0, Math.PI * 2);
  context.fillStyle = color;
  context.fill();
}

window.addEventListener('resize', () => {
  if (state.stats && state.page === 'overview') {
    renderStats(state.stats);
  }
});

/* --------------------------------------------------------------- Setup --- */

async function pollSetup() {
  if (state.page !== 'setup' || !canCallAdmin()) return;
  try {
    state.setup = await loadSetupState();
    renderSetupPage();
    renderTunnelAll();
  } catch {
    /* transient */
  }
}

function renderSetupPage() {
  const container = qs('#setup-current');
  if (!container || !state.setup) return;
  const network = state.setup.network || {};
  container.innerHTML = '';

  container.appendChild(pill(`Mode: ${capitalize(network.mode || 'lan')}`, 'muted'));
  container.appendChild(pill(`Port ${network.port || 5080}`, 'muted'));
  container.appendChild(pill(
    state.setup.restartRequired ? 'Restart required' : 'Configuration applied',
    state.setup.restartRequired ? 'warn' : 'ok'
  ));
  if (network.tunnelConfigured) {
    container.appendChild(pill('Tunnel token saved', 'muted'));
  }
  if (state.setup.urlsOverridden) {
    container.appendChild(pill('URL set by --urls / ASPNETCORE_URLS', 'warn'));
  }

  const addresses = state.setup.addresses || [];
  const list = qs('#address-list');
  list.innerHTML = '';
  if (!addresses.length) {
    const item = document.createElement('li');
    item.textContent = 'No network interfaces detected.';
    list.appendChild(item);
  }
  for (const address of addresses) {
    const item = document.createElement('li');
    const tag = document.createElement('span');
    tag.className = 'tag';
    tag.textContent = address.kind;
    const text = document.createElement('span');
    text.textContent = `${address.interface} · ${address.address}`;
    item.append(tag, text);
    list.appendChild(item);
  }
}

function pill(text, kind) {
  const element = document.createElement('span');
  element.className = `pill ${kind === 'ok' ? 'pill--ok' : kind === 'warn' ? 'pill--warn' : 'pill--muted'}`;
  element.textContent = text;
  return element;
}

/* ------------------------------------------------------------ Radio DJ --- */

function applyAdminRadioDj(settings) {
  qs('#radio-dj-enabled').checked = settings.enabled !== false;
  qs('#radio-dj-station').value = settings.stationName || 'Jesty FM';
  qs('#radio-dj-voice').value = settings.voice || 'jesty-dj.wav';
  qs('#radio-dj-style').value = settings.style || 'balanced';
  const statusNode = qs('#radio-dj-engine-status');
  if (settings.ttsConfigured) {
    statusNode.textContent = settings.llmConfigured
      ? 'Voice server connected · local AI script writer active.'
      : 'Voice server connected · using built-in radio scripts.';
  } else {
    statusNode.textContent = 'No local voice server configured (set RadioDj__TtsUrl in Docker / appsettings).';
  }
}

const RADIO_DJ_SETUP_COMMAND =
  'curl -fsSL https://raw.githubusercontent.com/davidfilimon/jesty-public/main/scripts/radio-dj-setup.sh | sh';

function renderAdminRadioDjLive(status) {
  const pillNode = qs('#radio-dj-live-pill');
  const detail = qs('#radio-dj-live-detail');
  if (!status) {
    pillNode.textContent = 'Unknown';
    pillNode.className = 'pill pill--muted';
    detail.textContent = 'Could not read the live Radio DJ status.';
    return;
  }
  let label = 'Not configured';
  let kind = 'muted';
  let text = 'No voice server is configured. Run the setup command, then press Check again.';
  if (status.ttsConfigured && !status.ttsReachable) {
    label = 'Unreachable';
    kind = 'warn';
    text = 'The configured voice server did not answer. Start the Radio DJ containers or check the URL.';
  } else if (status.ttsConfigured && status.ttsReachable && !status.enabled) {
    label = 'Disabled';
    kind = 'muted';
    text = 'The voice server is reachable, but Radio DJ is disabled on this server.';
  } else if (status.ttsConfigured && status.ready) {
    label = 'Ready';
    kind = 'ok';
    if (status.llmReachable) {
      text = 'Voice server reachable · local AI script writer reachable.';
    } else if (status.llmConfigured) {
      text = 'Voice server reachable · AI script writer unreachable, using built-in scripts.';
    } else {
      text = 'Voice server reachable · using built-in scripts.';
    }
  }
  pillNode.textContent = label;
  pillNode.className = `pill pill--${kind}`;
  detail.textContent = text;
}

async function loadAdminRadioDjLive(forceRefresh = false) {
  if (!canCallAdmin()) return;
  const pillNode = qs('#radio-dj-live-pill');
  if (forceRefresh) {
    pillNode.textContent = 'Checking';
    pillNode.className = 'pill pill--muted';
  }
  try {
    const status = await api(`/api/radio-dj/status${forceRefresh ? '?refresh=true' : ''}`);
    renderAdminRadioDjLive(status);
  } catch {
    renderAdminRadioDjLive(null);
  }
}

async function loadAdminRadioDj() {
  if (!canCallAdmin()) return;
  const error = qs('#radio-dj-error');
  try {
    const settings = await api('/api/admin/radio-dj');
    applyAdminRadioDj(settings);
    error.hidden = true;
    await loadAdminRadioDjLive(false);
  } catch (caught) {
    error.hidden = false;
    error.textContent = caught.message;
  }
}

qs('#radio-dj-check').addEventListener('click', async () => {
  const button = qs('#radio-dj-check');
  button.disabled = true;
  button.textContent = 'Checking…';
  await loadAdminRadioDjLive(true);
  button.disabled = false;
  button.textContent = 'Check again';
});

qs('#radio-dj-copy-setup').addEventListener('click', async () => {
  const notice = qs('#radio-dj-copy-notice');
  notice.hidden = true;
  try {
    if (navigator.clipboard) {
      await navigator.clipboard.writeText(RADIO_DJ_SETUP_COMMAND);
    } else {
      const area = document.createElement('textarea');
      area.value = RADIO_DJ_SETUP_COMMAND;
      area.style.position = 'fixed';
      area.style.opacity = '0';
      document.body.appendChild(area);
      area.select();
      document.execCommand('copy');
      area.remove();
    }
    notice.hidden = false;
    notice.textContent = 'Setup command copied. Run it in the folder with docker-compose.yml.';
  } catch {
    notice.hidden = false;
    notice.textContent = RADIO_DJ_SETUP_COMMAND;
  }
});

qs('#radio-dj-form').addEventListener('submit', async (event) => {
  event.preventDefault();
  const button = $('button[type=submit]', event.currentTarget);
  const error = qs('#radio-dj-error');
  const notice = qs('#radio-dj-notice');
  error.hidden = true;
  notice.hidden = true;
  button.disabled = true;
  button.textContent = 'Saving…';
  try {
    const updated = await api('/api/admin/radio-dj', {
      method: 'PUT',
      body: JSON.stringify({
        enabled: qs('#radio-dj-enabled').checked,
        stationName: qs('#radio-dj-station').value.trim(),
        voice: qs('#radio-dj-voice').value.trim(),
        style: qs('#radio-dj-style').value
      })
    });
    applyAdminRadioDj(updated);
    notice.hidden = false;
    notice.textContent = 'Radio DJ settings saved.';
    void loadAdminRadioDjLive(true);
  } catch (caught) {
    error.hidden = false;
    error.textContent = caught.message;
  } finally {
    button.disabled = false;
    button.textContent = 'Save Radio DJ';
  }
});

let adminRadioDjPreview = null;
let adminRadioDjPreviewUrl = '';

function stopAdminRadioDjPreview() {
  if (adminRadioDjPreview) {
    adminRadioDjPreview.pause();
    adminRadioDjPreview = null;
  }
  if (adminRadioDjPreviewUrl) {
    URL.revokeObjectURL(adminRadioDjPreviewUrl);
    adminRadioDjPreviewUrl = '';
  }
}

qs('#radio-dj-preview').addEventListener('click', async () => {
  const button = qs('#radio-dj-preview');
  const error = qs('#radio-dj-error');
  const notice = qs('#radio-dj-notice');
  error.hidden = true;
  notice.hidden = true;
  if (adminRadioDjPreview && !adminRadioDjPreview.paused) {
    stopAdminRadioDjPreview();
    button.textContent = 'Preview voice';
    return;
  }
  stopAdminRadioDjPreview();
  button.disabled = true;
  button.textContent = 'Generating…';
  try {
    const intro = await api('/api/radio-dj/preview', {
      method: 'POST',
      body: JSON.stringify({
        voice: qs('#radio-dj-voice').value.trim(),
        localHour: new Date().getHours()
      })
    });
    if (!intro.hasAudio || !intro.audioUrl) {
      throw new Error('The voice server did not return any audio.');
    }
    const response = await fetch(intro.audioUrl, {
      headers: state.tokens?.accessToken
        ? { Authorization: `Bearer ${state.tokens.accessToken}` }
        : {}
    });
    if (!response.ok) {
      throw new Error(`Could not load the voice preview (${response.status}).`);
    }
    const blob = await response.blob();
    if (!blob.size) {
      throw new Error('The voice preview was empty.');
    }
    adminRadioDjPreviewUrl = URL.createObjectURL(blob);
    adminRadioDjPreview = new Audio(adminRadioDjPreviewUrl);
    adminRadioDjPreview.volume = 0.9;
    adminRadioDjPreview.onended = () => {
      stopAdminRadioDjPreview();
      button.disabled = false;
      button.textContent = 'Preview voice';
    };
    adminRadioDjPreview.onerror = () => {
      stopAdminRadioDjPreview();
      error.hidden = false;
      error.textContent = 'The voice preview could not be played.';
      button.disabled = false;
      button.textContent = 'Preview voice';
    };
    await adminRadioDjPreview.play();
    button.textContent = 'Stop preview';
    button.disabled = false;
  } catch (caught) {
    stopAdminRadioDjPreview();
    error.hidden = false;
    error.textContent = caught.message || 'Could not generate a voice preview.';
    button.disabled = false;
    button.textContent = 'Preview voice';
  }
});

qs('#restart-server').addEventListener('click', async () => {
  const button = qs('#restart-server');
  button.disabled = true;
  button.textContent = 'Restarting…';
  setPill('Restarting…', 'warn');
  try {
    await api('/api/setup/restart', { method: 'POST' });
  } catch (caught) {
    setPill(caught.message, 'error');
    button.disabled = false;
    button.textContent = 'Restart server';
    return;
  }

  for (let attempt = 0; attempt < 90; attempt++) {
    await sleep(1000);
    try {
      const response = await fetch('/health', { cache: 'no-store' });
      if (response.ok) {
        window.location.reload();
        return;
      }
    } catch {
      /* still restarting */
    }
  }
  setPill('Server did not come back', 'error');
});

/* ------------------------------------------------------------- Console --- */

async function pollLogs() {
  if (state.page !== 'console' || !canCallAdmin()) return;
  try {
    const entries = await api('/api/server/logs/live?limit=300');
    renderLogs(entries);
  } catch {
    /* transient */
  }
}

function renderLogs(entries) {
  const output = qs('#log-output');
  output.textContent = entries.map((entry) => {
    const time = new Date(entry.timestampUtc || entry.timestamp).toLocaleTimeString();
    const level = (entry.level || 'Information').padEnd(11);
    const exception = entry.exception ? `\n${entry.exception.split('\n')[0]}` : '';
    return `${time}  ${level} ${entry.category}: ${entry.message}${exception}`;
  }).join('\n');

  if (qs('#follow-logs').checked) {
    output.scrollTop = output.scrollHeight;
  }
}

qs('#clear-logs').addEventListener('click', () => {
  qs('#log-output').textContent = '';
});

qs('#command-form').addEventListener('submit', async (event) => {
  event.preventDefault();
  const input = qs('#command-input');
  const command = input.value.trim();
  if (!command) return;

  state.commandHistory.push(command);
  state.historyIndex = state.commandHistory.length;
  input.value = '';
  appendCommand(`$ ${command}`);

  try {
    const result = await api('/api/server/console', {
      method: 'POST',
      body: JSON.stringify({ command })
    });
    appendCommand((result.output || []).join('\n'));
  } catch (caught) {
    appendCommand(caught.message);
  }
});

qs('#command-input').addEventListener('keydown', (event) => {
  if (event.key === 'ArrowUp') {
    event.preventDefault();
    state.historyIndex = Math.max(0, state.historyIndex - 1);
    qs('#command-input').value = state.commandHistory[state.historyIndex] || '';
  } else if (event.key === 'ArrowDown') {
    event.preventDefault();
    state.historyIndex = Math.min(state.commandHistory.length, state.historyIndex + 1);
    qs('#command-input').value = state.commandHistory[state.historyIndex] || '';
  }
});

function appendCommand(text) {
  const output = qs('#command-output');
  output.textContent = `${output.textContent ? `${output.textContent}\n` : ''}${text}`;
  output.scrollTop = output.scrollHeight;
}

/* ----------------------------------------------------------- Server sync --- */

function syncNotice(id, message) {
  const node = qs(id);
  node.hidden = !message;
  node.textContent = message || '';
}

async function pollSync() {
  if (state.page !== 'sync' || !canCallAdmin()) return null;
  try {
    const config = await api('/api/sync/config');
    renderSyncPeers(config);
    setPill('Online', 'ok');
    return config;
  } catch (caught) {
    syncNotice('#sync-error', caught.message);
    return null;
  }
}

/** Refreshes the peer list and the space estimate for every peer. */
async function refreshSyncPlans() {
  const config = await pollSync();
  if (!config) return;
  await Promise.all((config.peers || []).map(async (peer) => {
    try {
      const plan = await api(`/api/sync/peers/${encodeURIComponent(peer.id)}/plan`);
      state.syncPlans.set(peer.id, plan);
    } catch {
      state.syncPlans.delete(peer.id);
    }
  }));
  renderSyncPeers(config);
}

async function loadSyncPlan(peerId) {
  syncNotice('#sync-error', '');
  try {
    const plan = await api(`/api/sync/peers/${encodeURIComponent(peerId)}/plan`);
    state.syncPlans.set(peerId, plan);
  } catch (caught) {
    state.syncPlans.delete(peerId);
    syncNotice('#sync-error', caught.message);
  }
  await pollSync();
}

function renderSyncPeers(config) {
  const list = qs('#sync-peer-list');
  list.textContent = '';
  const peers = config.peers || [];
  qs('#sync-empty').hidden = peers.length > 0;

  for (const peer of peers) {
    const item = document.createElement('li');
    item.className = 'sync-item';

    const text = document.createElement('div');
    text.className = 'sync-item__text';
    const name = document.createElement('strong');
    name.textContent = peer.name;
    const address = document.createElement('span');
    address.textContent = peer.baseUrl;
    const last = document.createElement('span');
    last.textContent = peer.lastSyncAt
      ? `Last sync ${new Date(peer.lastSyncAt).toLocaleString()}`
      : 'Never synced';
    text.append(name, address, last);
    if (peer.lastSyncError) {
      const error = document.createElement('span');
      error.className = 'sync-item__error';
      error.textContent = peer.lastSyncError;
      text.append(error);
    }

    const actions = document.createElement('div');
    actions.className = 'sync-item__actions';
    const run = document.createElement('button');
    run.type = 'button';
    run.className = 'primary';
    run.textContent = 'Sync now';
    run.disabled = Boolean(config.status?.running);
    run.addEventListener('click', () => void startSync(peer.id));
    const check = document.createElement('button');
    check.type = 'button';
    check.className = 'ghost';
    check.textContent = 'Check space';
    check.disabled = Boolean(config.status?.running);
    check.addEventListener('click', () => void loadSyncPlan(peer.id));
    const remove = document.createElement('button');
    remove.type = 'button';
    remove.className = 'ghost';
    remove.textContent = 'Remove';
    remove.disabled = Boolean(config.status?.running);
    remove.addEventListener('click', () => void removeSyncPeer(peer));
    actions.append(run, check, remove);

    const plan = state.syncPlans.get(peer.id);
    if (plan) {
      const space = document.createElement('span');
      space.className = `sync-item__space${plan.canStart ? '' : ' sync-item__space--error'}`;
      space.textContent = plan.canStart
        ? `Needs ${formatBytes(plan.requiredWithHeadroomBytes)} free · ${formatBytes(plan.availableBytes)} available`
        : plan.reason || `Needs ${formatBytes(plan.requiredWithHeadroomBytes)} free · ${formatBytes(plan.availableBytes)} available`;
      text.append(space);
    }
    run.disabled = Boolean(config.status?.running) || Boolean(plan && !plan.canStart);

    item.append(text, actions);
    list.append(item);
  }

  const status = config.status;
  const statusNode = qs('#sync-status');
  if (status?.running) {
    statusNode.hidden = false;
    statusNode.textContent = `Syncing ${status.peerName || 'the server'}: `
      + `${status.processed} / ${status.total}`
      + (status.currentTitle ? ` · ${status.currentTitle}` : '');
  } else if (status?.message) {
    statusNode.hidden = false;
    statusNode.textContent = status.message;
  } else {
    statusNode.hidden = true;
  }
}

async function loadSyncLibraryPath() {
  try {
    const info = await api('/api/setup/library');
    qs('#sync-library-path').textContent = info.path;
  } catch {
    qs('#sync-library-path').textContent = 'unavailable';
  }
}

qs('#sync-library-edit').addEventListener('click', () => {
  setPage('setup');
  qs('#app-library-path').focus();
});

async function startSync(peerId) {
  syncNotice('#sync-error', '');
  let plan;
  try {
    plan = await api(`/api/sync/peers/${encodeURIComponent(peerId)}/plan`);
    state.syncPlans.set(peerId, plan);
  } catch (caught) {
    syncNotice('#sync-error', caught.message);
    await pollSync();
    return;
  }
  if (!plan.canStart) {
    syncNotice('#sync-error', plan.reason || 'Not enough free space for this sync.');
    await pollSync();
    return;
  }
  try {
    await api(`/api/sync/peers/${encodeURIComponent(peerId)}/run`, { method: 'POST' });
  } catch (caught) {
    syncNotice('#sync-error', caught.message);
  }
  await pollSync();
}

async function removeSyncPeer(peer) {
  if (!window.confirm(`Remove ${peer.name}? Its shared playlists disappear from this server.`)) {
    return;
  }
  syncNotice('#sync-error', '');
  try {
    await api(`/api/sync/peers/${encodeURIComponent(peer.id)}`, { method: 'DELETE' });
    state.syncPlans.delete(peer.id);
  } catch (caught) {
    syncNotice('#sync-error', caught.message);
  }
  await pollSync();
}

qs('#sync-refresh').addEventListener('click', () => void refreshSyncPlans());

qs('#sync-pair-form').addEventListener('submit', async (event) => {
  event.preventDefault();
  const code = qs('#sync-pair-code').value.trim();
  if (!code) return;
  syncNotice('#sync-pair-error', '');
  syncNotice('#sync-pair-notice', '');
  const button = qs('#sync-pair-form button[type=submit]');
  button.disabled = true;
  try {
    const peer = await api('/api/sync/peers/pair', {
      method: 'POST',
      body: JSON.stringify({ code })
    });
    qs('#sync-pair-code').value = '';
    syncNotice('#sync-pair-notice', `Connected to ${peer.name}. Press Sync now to copy its library.`);
    await loadSyncPlan(peer.id);
    await pollSync();
  } catch (caught) {
    syncNotice('#sync-pair-error', caught.message);
  } finally {
    button.disabled = false;
  }
});

qs('#sync-pairing-create').addEventListener('click', async () => {
  syncNotice('#sync-qr-error', '');
  try {
    const pairing = await api('/api/sync/pairing');
    qs('#sync-pairing-wrap').hidden = false;
    qs('#sync-pairing-code').value = pairing.code;
    if (navigator.clipboard) {
      navigator.clipboard.writeText(pairing.code).catch(() => {});
    }
  } catch (caught) {
    syncNotice('#sync-qr-error', caught.message);
  }
});

qs('#sync-qr-show').addEventListener('click', async () => {
  syncNotice('#sync-qr-error', '');
  const button = qs('#sync-qr-show');
  button.disabled = true;
  try {
    const response = await fetch('/api/server/connect/qr.png', {
      headers: state.tokens?.accessToken
        ? { Authorization: `Bearer ${state.tokens.accessToken}` }
        : {}
    });
    if (!response.ok) {
      throw new Error(`Could not create the code (${response.status}).`);
    }
    const blob = await response.blob();
    if (state.syncQrUrl) URL.revokeObjectURL(state.syncQrUrl);
    state.syncQrUrl = URL.createObjectURL(blob);
    const image = qs('#sync-qr');
    image.src = state.syncQrUrl;
    image.hidden = false;
    qs('#sync-qr-hide').hidden = false;
    button.hidden = true;
  } catch (caught) {
    syncNotice('#sync-qr-error', caught.message);
  } finally {
    button.disabled = false;
  }
});

qs('#sync-qr-hide').addEventListener('click', () => {
  if (state.syncQrUrl) URL.revokeObjectURL(state.syncQrUrl);
  state.syncQrUrl = '';
  const image = qs('#sync-qr');
  image.hidden = true;
  image.removeAttribute('src');
  qs('#sync-qr-hide').hidden = true;
  qs('#sync-qr-show').hidden = false;
});

/* ------------------------------------------------------------- Helpers --- */

function formatBytes(bytes) {
  if (!Number.isFinite(bytes) || bytes <= 0) return '0 B';
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit += 1;
  }
  return `${value.toFixed(unit === 0 || value >= 10 ? 0 : 1)} ${units[unit]}`;
}

function formatDuration(seconds) {
  const total = Math.max(0, Math.floor(seconds || 0));
  const days = Math.floor(total / 86400);
  const hours = Math.floor((total % 86400) / 3600);
  const minutes = Math.floor((total % 3600) / 60);
  if (days > 0) return `${days}d ${hours}h`;
  if (hours > 0) return `${hours}h ${minutes}m`;
  return `${minutes}m`;
}

function formatNumber(value) {
  return numberFormat.format(Math.round((value || 0) * 10) / 10);
}

function capitalize(value) {
  return value ? `${value[0].toUpperCase()}${value.slice(1)}` : '';
}

function sleep(ms) {
  return new Promise((resolve) => window.setTimeout(resolve, ms));
}

void boot();
