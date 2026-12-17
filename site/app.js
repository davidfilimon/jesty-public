(() => {
  const REPO = 'davidfilimon/jesty-public';
  const RELEASES_LATEST_URL = `https://github.com/${REPO}/releases/latest`;
  const RELEASE_API_URL = `https://api.github.com/repos/${REPO}/releases/latest`;
  const CACHE_KEY = 'jesty-latest-release-v1';
  const CACHE_TTL_MS = 10 * 60 * 1000;

  const DESKTOP_ASSETS = {
    macos: [
      {
        id: 'mac-arm64',
        label: 'macOS (Apple Silicon)',
        detail: 'M-series Macs · Signed & notarized .dmg',
        pattern: 'Jesty_{v}_aarch64.dmg',
        arch: 'arm64',
      },
      {
        id: 'mac-x64',
        label: 'macOS (Intel)',
        detail: 'x86_64 Macs · Signed & notarized .dmg',
        pattern: 'Jesty_{v}_x64.dmg',
        arch: 'x64',
      },
    ],
    windows: [
      {
        id: 'win-exe',
        label: 'Windows Installer (.exe)',
        detail: 'Windows 10 / 11 (x86_64) · NSIS setup',
        pattern: 'Jesty_{v}_x64-setup.exe',
        arch: 'x64',
      },
      {
        id: 'win-msi',
        label: 'Windows MSI Package (.msi)',
        detail: 'Windows 10 / 11 (x86_64)',
        pattern: 'Jesty_{v}_x64_en-US.msi',
        arch: 'x64',
      },
    ],
    linux: [
      {
        id: 'linux-amd64-appimage',
        label: 'Linux AppImage (x86_64)',
        detail: 'Portable single-file image · Most 64-bit PCs',
        pattern: 'Jesty_{v}_amd64.AppImage',
        arch: 'x64',
      },
      {
        id: 'linux-amd64-deb',
        label: 'Debian / Ubuntu .deb (x86_64)',
        detail: 'Ubuntu, Debian, Mint, Pop!_OS',
        pattern: 'Jesty_{v}_amd64.deb',
        arch: 'x64',
      },
      {
        id: 'linux-arm64-appimage',
        label: 'Linux AppImage (ARM64)',
        detail: 'Raspberry Pi & 64-bit ARM desktops',
        pattern: 'Jesty_{v}_aarch64.AppImage',
        arch: 'arm64',
      },
      {
        id: 'linux-arm64-deb',
        label: 'Debian / Ubuntu .deb (ARM64)',
        detail: 'Ubuntu / Debian on 64-bit ARM',
        pattern: 'Jesty_{v}_arm64.deb',
        arch: 'arm64',
      },
    ],
  };

  const SERVER_ASSETS = [
    {
      id: 'srv-linux-x64',
      label: 'Linux (x86_64)',
      detail: 'Self-contained .NET 10 binary (.tar.gz)',
      pattern: 'jesty-server-{v}-linux-x64.tar.gz',
      os: 'linux',
      arch: 'x64',
    },
    {
      id: 'srv-linux-arm64',
      label: 'Linux (ARM64)',
      detail: 'Raspberry Pi 4 / 5 and 64-bit ARM servers',
      pattern: 'jesty-server-{v}-linux-arm64.tar.gz',
      os: 'linux',
      arch: 'arm64',
    },
    {
      id: 'srv-osx-arm64',
      label: 'macOS (Apple Silicon)',
      detail: 'M-series Macs',
      pattern: 'jesty-server-{v}-osx-arm64.tar.gz',
      os: 'macos',
      arch: 'arm64',
    },
    {
      id: 'srv-osx-x64',
      label: 'macOS (Intel)',
      detail: 'x86_64 Macs',
      pattern: 'jesty-server-{v}-osx-x64.tar.gz',
      os: 'macos',
      arch: 'x64',
    },
    {
      id: 'srv-win-x64',
      label: 'Windows (x86_64)',
      detail: 'Windows 10 / 11 / Server (.zip)',
      pattern: 'jesty-server-{v}-win-x64.zip',
      os: 'windows',
      arch: 'x64',
    },
  ];

  const OS_FOOTNOTES = {
    macos: 'Signed with Developer ID and notarized by Apple.',
    windows: 'If SmartScreen prompts on first launch, click "More info" -> "Run anyway".',
    linux: 'For AppImage, run chmod +x Jesty_*.AppImage; for .deb, run sudo apt install ./Jesty_*.deb.',
  };

  function setupThemeToggle() {
    const btn = document.getElementById('theme-toggle');
    if (!btn) return;
    btn.addEventListener('click', () => {
      const next = document.documentElement.dataset.theme === 'light' ? 'dark' : 'light';
      if (next === 'light') {
        document.documentElement.dataset.theme = 'light';
      } else {
        delete document.documentElement.dataset.theme;
      }
      try {
        localStorage.setItem('jesty-theme', next);
      } catch {
        // Ignore storage restrictions.
      }
    });
  }

  function setupMobileMenu() {
    const menuBtn = document.querySelector('.menu-btn');
    const menuLabel = document.querySelector('.menu-btn-label');
    const siteNav = document.getElementById('site-nav');
    if (!menuBtn || !siteNav) return;

    const setMenuOpen = (open) => {
      menuBtn.setAttribute('aria-expanded', String(open));
      siteNav.classList.toggle('is-open', open);
      if (menuLabel) menuLabel.textContent = open ? 'Close' : 'Menu';
    };

    menuBtn.addEventListener('click', () => {
      setMenuOpen(menuBtn.getAttribute('aria-expanded') !== 'true');
    });

    siteNav.querySelectorAll('a').forEach((link) => {
      link.addEventListener('click', () => setMenuOpen(false));
    });

    document.addEventListener('keydown', (event) => {
      if (event.key === 'Escape' && menuBtn.getAttribute('aria-expanded') === 'true') {
        setMenuOpen(false);
        menuBtn.focus();
      }
    });
  }

  function setupCopyButtons() {
    for (const btn of document.querySelectorAll('.copy-btn')) {
      let resetTimer = null;
      btn.addEventListener('click', async () => {
        const targetId = btn.getAttribute('data-copy-target');
        const code = targetId ? document.getElementById(targetId) : null;
        if (!code) return;
        const value = code.textContent.trim();
        try {
          await navigator.clipboard.writeText(value);
        } catch {
          const temp = document.createElement('textarea');
          temp.value = value;
          temp.setAttribute('readonly', '');
          temp.style.position = 'fixed';
          temp.style.opacity = '0';
          document.body.appendChild(temp);
          temp.select();
          document.execCommand('copy');
          document.body.removeChild(temp);
        }

        btn.textContent = 'Copied';
        btn.classList.add('is-copied');
        clearTimeout(resetTimer);
        resetTimer = setTimeout(() => {
          btn.textContent = 'Copy';
          btn.classList.remove('is-copied');
        }, 1800);
      });
    }
  }

  function formatBytes(bytes) {
    if (!Number.isFinite(bytes) || bytes <= 0) return '';
    return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  }

  function detectAppleSiliconViaWebGL() {
    try {
      const canvas = document.createElement('canvas');
      const gl = canvas.getContext('webgl') || canvas.getContext('experimental-webgl');
      if (!gl) return null;
      const dbg = gl.getExtension('WEBGL_debug_renderer_info');
      if (!dbg) return null;
      const renderer = String(gl.getParameter(dbg.UNMASKED_RENDERER_WEBGL) || '');
      if (/Apple\s+(M\d|GPU)/i.test(renderer)) return 'arm64';
      if (/Intel|AMD|Radeon/i.test(renderer)) return 'x64';
      return null;
    } catch {
      return null;
    }
  }

  async function detectPlatform() {
    const ua = navigator.userAgent || '';
    const platformStr = navigator.platform || '';

    let os = 'linux';
    let mobile = false;
    let arch = null;

    if (/iPhone|iPad|iPod/i.test(ua) || (platformStr === 'MacIntel' && navigator.maxTouchPoints > 1)) {
      os = 'ios';
      mobile = true;
    } else if (/Android/i.test(ua)) {
      os = 'android';
      mobile = true;
    } else if (/Win/i.test(platformStr) || /Windows/i.test(ua)) {
      os = 'windows';
    } else if (/Mac/i.test(platformStr) || /Macintosh|Mac OS X/i.test(ua)) {
      os = 'macos';
    } else if (/Linux|X11/i.test(platformStr) || /Linux/i.test(ua)) {
      os = 'linux';
    }

    if (navigator.userAgentData?.getHighEntropyValues) {
      try {
        const hints = await navigator.userAgentData.getHighEntropyValues(['architecture', 'platform']);
        const hintPlatform = String(hints.platform || '').toLowerCase();
        if (hintPlatform === 'macos') os = 'macos';
        else if (hintPlatform === 'windows') os = 'windows';
        else if (hintPlatform === 'linux') os = 'linux';
        else if (hintPlatform === 'android') { os = 'android'; mobile = true; }

        const hintArch = String(hints.architecture || '').toLowerCase();
        if (hintArch === 'arm' || hintArch === 'arm64' || hintArch === 'aarch64') {
          arch = 'arm64';
        } else if (hintArch === 'x86') {
          arch = 'x64';
        }
      } catch {
        // Fall through to legacy UA / WebGL checks.
      }
    }

    if (!arch) {
      if (os === 'macos') {
        arch = detectAppleSiliconViaWebGL() || 'arm64';
      } else if (/aarch64|arm64/i.test(ua) || /aarch64|arm64/i.test(platformStr)) {
        arch = 'arm64';
      } else {
        arch = 'x64';
      }
    }

    return { os, arch, mobile };
  }

  async function fetchLatestRelease() {
    try {
      const cachedRaw = sessionStorage.getItem(CACHE_KEY);
      if (cachedRaw) {
        const cached = JSON.parse(cachedRaw);
        if (Date.now() - cached.fetchedAt < CACHE_TTL_MS && cached.release?.tag) {
          return cached.release;
        }
      }
    } catch {
      // Ignore sessionStorage failures.
    }

    const res = await fetch(RELEASE_API_URL, {
      headers: { Accept: 'application/vnd.github+json' },
    });
    if (!res.ok) throw new Error(`GitHub API HTTP ${res.status}`);

    const data = await res.json();
    const assetsByName = {};
    for (const asset of data.assets || []) {
      assetsByName[asset.name] = {
        name: asset.name,
        url: asset.browser_download_url,
        size: asset.size,
      };
    }
    const release = {
      tag: data.tag_name || '',
      version: String(data.tag_name || '').replace(/^v/i, ''),
      htmlUrl: data.html_url || RELEASES_LATEST_URL,
      assetsByName,
    };

    try {
      sessionStorage.setItem(CACHE_KEY, JSON.stringify({ fetchedAt: Date.now(), release }));
    } catch {
      // Ignore quota failures.
    }
    return release;
  }

  function resolveAsset(entry, release) {
    if (!release) {
      return { url: RELEASES_LATEST_URL, sizeText: '', filename: '', resolved: false };
    }
    const filename = entry.pattern.replace('{v}', release.version);
    const found = release.assetsByName[filename];
    if (found) {
      return {
        url: found.url,
        sizeText: formatBytes(found.size),
        filename,
        resolved: true,
      };
    }
    return {
      url: release.htmlUrl || RELEASES_LATEST_URL,
      sizeText: '',
      filename,
      resolved: false,
    };
  }

  function pickRecommendedDesktop(detected, release) {
    if (detected.os === 'macos') {
      const item = DESKTOP_ASSETS.macos.find((x) => x.arch === detected.arch) || DESKTOP_ASSETS.macos[0];
      return {
        osTab: 'macos',
        entry: item,
        ctaLabel: item.arch === 'arm64' ? 'Download for macOS (Apple Silicon)' : 'Download for macOS (Intel)',
        envLabel: `Detected: macOS · ${item.arch === 'arm64' ? 'Apple Silicon' : 'Intel x86_64'}`,
        asset: resolveAsset(item, release),
      };
    }
    if (detected.os === 'windows') {
      const item = DESKTOP_ASSETS.windows[0];
      return {
        osTab: 'windows',
        entry: item,
        ctaLabel: 'Download for Windows',
        envLabel: 'Detected: Windows (x86_64)',
        asset: resolveAsset(item, release),
      };
    }
    if (detected.os === 'linux') {
      const item =
        DESKTOP_ASSETS.linux.find((x) => x.arch === detected.arch && x.id.includes('appimage')) ||
        DESKTOP_ASSETS.linux[0];
      return {
        osTab: 'linux',
        entry: item,
        ctaLabel: `Download for Linux (${item.arch === 'arm64' ? 'ARM64' : 'x86_64'})`,
        envLabel: `Detected: Linux · ${item.arch === 'arm64' ? 'ARM64' : 'x86_64'}`,
        asset: resolveAsset(item, release),
      };
    }
    const fallback = DESKTOP_ASSETS.macos[0];
    return {
      osTab: 'macos',
      entry: fallback,
      ctaLabel: 'Browse Desktop Downloads',
      ctaHref: '#desktop',
      envLabel: `Detected: ${detected.os === 'ios' ? 'iPhone / iPad' : 'Android'}`,
      asset: resolveAsset(fallback, release),
    };
  }

  function createTrackRow(index, { title, detail, filename, url, sizeText, isCurrent }) {
    const li = document.createElement('li');
    li.className = isCurrent ? 'track-row is-current' : 'track-row';

    const num = document.createElement('span');
    num.className = 'track-num';
    num.textContent = String(index + 1).padStart(2, '0');

    const info = document.createElement('div');
    info.className = 'track-info';

    const titleEl = document.createElement('div');
    titleEl.className = 'track-title';
    const nameSpan = document.createElement('span');
    nameSpan.textContent = title;
    titleEl.appendChild(nameSpan);
    if (isCurrent) {
      const rec = document.createElement('span');
      rec.className = 'rec-pill';
      rec.textContent = 'Your system';
      titleEl.appendChild(rec);
    }

    const sub = document.createElement('div');
    sub.className = 'track-sub';
    sub.textContent = filename ? `${detail} · ${filename}` : detail;

    info.append(titleEl, sub);

    const sizeEl = document.createElement('span');
    sizeEl.className = 'track-size';
    sizeEl.textContent = sizeText || '—';

    const action = document.createElement('div');
    action.className = 'track-action';

    const link = document.createElement('a');
    link.className = isCurrent ? 'pill pill--accent pill--sm' : 'pill pill--ghost pill--sm';
    link.href = url;
    link.textContent = 'Download';
    if (!url.includes('/releases/download/')) {
      link.target = '_blank';
      link.rel = 'noopener noreferrer';
    }
    action.appendChild(link);

    li.append(num, info, sizeEl, action);
    return li;
  }

  function renderDesktopList(osTab, recommendedId, release) {
    const list = document.getElementById('desktop-list');
    const footnote = document.getElementById('desktop-footnote');
    if (!list) return;

    list.replaceChildren();
    const entries = DESKTOP_ASSETS[osTab] || DESKTOP_ASSETS.macos;
    entries.forEach((entry, index) => {
      const resolved = resolveAsset(entry, release);
      list.appendChild(
        createTrackRow(index, {
          title: entry.label,
          detail: entry.detail,
          filename: resolved.filename,
          url: resolved.url,
          sizeText: resolved.sizeText,
          isCurrent: entry.id === recommendedId,
        })
      );
    });

    for (const tab of document.querySelectorAll('.tab')) {
      tab.setAttribute('aria-selected', String(tab.dataset.os === osTab));
    }

    if (footnote) {
      footnote.textContent = OS_FOOTNOTES[osTab] || '';
    }
  }

  function renderServerList(detected, release) {
    const list = document.getElementById('server-list');
    if (!list) return;

    list.replaceChildren();
    SERVER_ASSETS.forEach((entry, index) => {
      const resolved = resolveAsset(entry, release);
      const matchesHost = entry.os === detected.os && entry.arch === detected.arch;
      list.appendChild(
        createTrackRow(index, {
          title: entry.label,
          detail: entry.detail,
          filename: resolved.filename,
          url: resolved.url,
          sizeText: resolved.sizeText,
          isCurrent: matchesHost,
        })
      );
    });
  }

  async function init() {
    setupThemeToggle();
    setupMobileMenu();
    setupCopyButtons();

    const detectedPromise = detectPlatform();
    let release = null;
    try {
      release = await fetchLatestRelease();
    } catch {
      release = null;
    }

    const detected = await detectedPromise;
    const pick = pickRecommendedDesktop(detected, release);

    const releaseTag = document.getElementById('release-tag');
    if (releaseTag) {
      releaseTag.textContent = release?.tag ? `Release ${release.tag}` : 'Latest release';
    }

    const navPill = document.getElementById('nav-release-pill');
    if (navPill) {
      if (release?.tag) navPill.textContent = release.tag;
      if (release?.htmlUrl) navPill.href = release.htmlUrl;
    }

    const previewVersion = document.getElementById('preview-version');
    if (previewVersion && release?.tag) {
      previewVersion.textContent = release.tag;
    }

    const previewTarget = document.getElementById('preview-target');
    if (previewTarget) {
      previewTarget.textContent = pick.envLabel.replace(/^Detected:\s*/, 'Ready for ');
    }

    const envEl = document.getElementById('detected-env');
    if (envEl) envEl.textContent = pick.envLabel;

    const primaryBtn = document.getElementById('primary-download');
    const primaryLabel = document.getElementById('primary-download-label');
    const subnote = document.getElementById('primary-subnote');
    const notesLink = document.getElementById('release-notes-link');

    if (primaryLabel) primaryLabel.textContent = pick.ctaLabel;
    if (primaryBtn) primaryBtn.href = pick.ctaHref || pick.asset.url;
    if (notesLink && release?.htmlUrl) notesLink.href = release.htmlUrl;

    if (subnote) {
      if (detected.mobile) {
        subnote.textContent =
          'Viewing on mobile — desktop installers and Docker server setup are listed below.';
      } else if (pick.asset.resolved) {
        const parts = [pick.asset.filename, pick.asset.sizeText].filter(Boolean);
        subnote.textContent = `Direct download · ${parts.join(' · ')} · Not your system? Switch tabs below.`;
      } else {
        subnote.textContent = 'Opens the latest release on GitHub.';
      }
    }

    const androidLink = document.getElementById('android-apk-link');
    const androidMeta = document.getElementById('android-apk-meta');
    if (androidLink && release) {
      const apk = release.assetsByName[`jesty-android-${release.version}.apk`];
      if (apk) {
        androidLink.href = apk.url;
        if (androidMeta) androidMeta.textContent = `${apk.name} (${formatBytes(apk.size)}) ↗`;
      } else if (release.htmlUrl) {
        androidLink.href = release.htmlUrl;
      }
    }

    let activeTab = pick.osTab;
    const recommendedDesktopId = detected.mobile ? '' : pick.entry.id;
    renderDesktopList(activeTab, recommendedDesktopId, release);
    renderServerList(detected, release);

    for (const tab of document.querySelectorAll('.tab')) {
      tab.addEventListener('click', () => {
        activeTab = tab.dataset.os || 'macos';
        renderDesktopList(activeTab, recommendedDesktopId, release);
      });
    }
  }

  init();
})();
