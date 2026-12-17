import { useEffect, useState, type FormEvent } from 'react'
import {
  checkServerReachable,
  forgetServer,
  getRememberedUsername,
  getSavedServers,
  getServerName,
  getServerNames,
  getServerUrl,
  normalizeServerUrl,
  rememberServer,
  setServerName,
} from './serverUrl'
import { getRegistrationStatus, type RegistrationStatus } from './api'
import { Icon } from './Icon'
import { JestyLogo } from './Logo'

export type Theme = 'light' | 'dark'
export type AuthMode = 'login' | 'register'

export function ServerAddressForm({
  compact = false,
  onSave,
}: {
  compact?: boolean
  onSave: (origin: string) => void
}) {
  const [value, setValue] = useState('')
  const [name, setName] = useState('')
  const [error, setError] = useState('')
  const [checking, setChecking] = useState(false)
  const normalized = normalizeServerUrl(value)
  // The default server injected by the desktop shell is not in the saved list
  // yet, so the first "Use server" click must still be allowed to remember it.
  const unchanged = normalized === getServerUrl()
    && (normalized === '' || getSavedServers().includes(normalized))
  const canSubmit = !checking && value.trim() !== '' && normalized !== null && !unchanged

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (normalized === null || normalized === '') {
      setError('Enter an address like localhost:5080 or https://music.example.com.')
      return
    }
    setChecking(true)
    setError('')
    const reachable = await checkServerReachable(normalized)
    setChecking(false)
    if (!reachable) {
      setError('Could not reach a Jesty server at this address. Check the address and that the server is running.')
      return
    }
    rememberServer(normalized)
    if (normalized && name.trim()) {
      setServerName(normalized, name)
    }
    onSave(normalized)
    setValue(normalized)
  }

  return (
    <form className={compact ? 'server-form server-form--compact' : 'server-form'} onSubmit={submit}>
      <label htmlFor={compact ? 'login-server' : 'profile-server'}>Server address</label>
      <div className="server-form__row">
        <input
          autoCapitalize="off"
          autoComplete="url"
          id={compact ? 'login-server' : 'profile-server'}
          inputMode="url"
          onChange={(event) => {
            setValue(event.target.value)
            setError('')
          }}
          placeholder="localhost:5080"
          spellCheck={false}
          value={value}
        />
        <button className="primary-button" disabled={!canSubmit} type="submit">
          {checking ? 'Checking…' : 'Use server'}
        </button>
      </div>
      <label htmlFor={compact ? 'login-server-name' : 'profile-server-name'}>
        Server name (optional)
      </label>
      <input
        autoComplete="off"
        id={compact ? 'login-server-name' : 'profile-server-name'}
        maxLength={60}
        onChange={(event) => setName(event.target.value)}
        placeholder="e.g. Home server"
        spellCheck={false}
        value={name}
      />
      {error && <p className="form-error" role="alert">{error}</p>}
    </form>
  )
}

export function ServerPicker({
  current,
  onSelect,
}: {
  current: string
  onSelect: (origin: string) => void
}) {
  const [servers, setServers] = useState(getSavedServers)
  const [names, setNames] = useState(getServerNames)
  const [adding, setAdding] = useState(false)
  const [renaming, setRenaming] = useState<string | null>(null)
  const [renameValue, setRenameValue] = useState('')

  function select(origin: string) {
    onSelect(origin)
    setServers(getSavedServers())
    setNames(getServerNames())
  }

  function remove(origin: string) {
    forgetServer(origin)
    setServers(getSavedServers())
    setNames(getServerNames())
    if (renaming === origin) setRenaming(null)
  }

  function startRename(origin: string) {
    setRenaming(origin)
    setRenameValue(names[origin] ?? getServerName(origin))
  }

  function saveRename(event: FormEvent<HTMLFormElement>, origin: string) {
    event.preventDefault()
    setServerName(origin, renameValue)
    setNames(getServerNames())
    setRenaming(null)
  }

  const options = ['', ...servers]

  return (
    <div className="server-picker">
      <div className="server-picker__header">
        <span className="server-picker__label">Server</span>
        <button className="text-button" type="button" onClick={() => setAdding((value) => !value)}>
          {adding ? 'Cancel' : 'Add server'}
        </button>
      </div>
      <ul className="server-picker__list">
        {options.map((server) => {
          const name = server ? names[server] ?? '' : ''
          return (
            <li
              key={server || 'this-server'}
              className={
                server === current
                  ? 'server-picker__item server-picker__item--active'
                  : 'server-picker__item'
              }
            >
              {server && renaming === server ? (
                <form className="server-picker__rename" onSubmit={(event) => saveRename(event, server)}>
                  <input
                    aria-label={`Name for ${server}`}
                    autoFocus
                    maxLength={60}
                    onChange={(event) => setRenameValue(event.target.value)}
                    placeholder="Server name"
                    spellCheck={false}
                    value={renameValue}
                  />
                  <button className="text-button" type="submit">Save</button>
                  <button className="text-button" type="button" onClick={() => setRenaming(null)}>
                    Cancel
                  </button>
                </form>
              ) : (
                <>
                  <button className="server-picker__select" type="button" onClick={() => select(server)}>
                    <span className="server-picker__name">
                      {name || server || 'This server'}
                    </span>
                    {name && server && (
                      <span className="server-picker__origin">{server}</span>
                    )}
                  </button>
                  {server && (
                    <>
                      <button
                        className="icon-button server-picker__action"
                        type="button"
                        onClick={() => startRename(server)}
                        aria-label={`Rename ${name || server}`}
                        title="Rename server"
                      >
                        <Icon name="pencil" size={14} />
                      </button>
                      <button
                        className="icon-button server-picker__action"
                        type="button"
                        onClick={() => remove(server)}
                        aria-label={`Remove ${name || server}`}
                        title="Remove server"
                      >
                        <Icon name="trash" size={14} />
                      </button>
                    </>
                  )}
                </>
              )}
            </li>
          )
        })}
      </ul>
      {adding && (
        <ServerAddressForm
          compact
          onSave={(origin) => {
            select(origin)
            setAdding(false)
          }}
        />
      )}
    </div>
  )
}

export function LoginScreen({
  mode,
  setMode,
  onSubmit,
  onChangeServer,
  error,
  busy,
  theme,
  onToggleTheme,
  serverUrl,
  isDesktop = false,
}: {
  mode: AuthMode
  setMode: (mode: AuthMode) => void
  onSubmit: (
    username: string,
    email: string,
    password: string,
    inviteCode: string,
  ) => Promise<void>
  onChangeServer: (origin: string) => void
  error: string
  busy: boolean
  theme: Theme
  onToggleTheme: () => void
  serverUrl: string
  isDesktop?: boolean
}) {
  const [username, setUsername] = useState(() => getRememberedUsername(serverUrl))
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [showPassword, setShowPassword] = useState(false)
  const [inviteCode, setInviteCode] = useState('')
  const [showServerMenu, setShowServerMenu] = useState(false)
  const [setupRequired, setSetupRequired] = useState(
    () => needsInitialServerSetup(serverUrl, isDesktop),
  )
  const [registration, setRegistration] = useState<{
    serverUrl: string
    status: RegistrationStatus | null
  } | null>(null)

  useEffect(() => {
    let active = true
    getRegistrationStatus()
      .then((status) => {
        if (active) setRegistration({ serverUrl, status })
      })
      .catch(() => {
        if (active) setRegistration({ serverUrl, status: null })
      })
    return () => {
      active = false
    }
  }, [serverUrl])

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    await onSubmit(username, email, password, inviteCode)
  }

  const status = registration?.serverUrl === serverUrl ? registration.status : null
  const requiresInvite = mode === 'register' && status?.requiresInvite === true
  const registrationClosed = mode === 'register' && status?.registrationOpen === false

  if (setupRequired) {
    return (
      <main className="auth-layout">
        <section className="auth-panel">
          <button
            className="icon-button theme-toggle auth-theme-toggle"
            type="button"
            onClick={onToggleTheme}
            aria-label={`Switch to ${theme === 'dark' ? 'light' : 'dark'} mode`}
            title={`Switch to ${theme === 'dark' ? 'light' : 'dark'} mode`}
          >
            <Icon name={theme === 'dark' ? 'sun' : 'moon'} />
          </button>
          <div className="auth-card">
            <div className="brand auth-brand">
              <span className="brand-mark"><JestyLogo size={30} /></span>
            </div>
            <h1>Add your server</h1>
            <p className="auth-server-hint">
              Enter your Jesty server address to continue.
            </p>
            <ServerAddressForm
              compact
              onSave={(origin) => {
                onChangeServer(origin)
                setSetupRequired(false)
              }}
            />
          </div>
        </section>
      </main>
    )
  }

  return (
    <main className="auth-layout">
      <section className="auth-panel">
        <button
          className="icon-button theme-toggle auth-theme-toggle"
          type="button"
          onClick={onToggleTheme}
          aria-label={`Switch to ${theme === 'dark' ? 'light' : 'dark'} mode`}
          title={`Switch to ${theme === 'dark' ? 'light' : 'dark'} mode`}
        >
          <Icon name={theme === 'dark' ? 'sun' : 'moon'} />
        </button>
        <button
          className="icon-button auth-server-toggle"
          type="button"
          onClick={() => setShowServerMenu((value) => !value)}
          aria-label="Servers"
          aria-expanded={showServerMenu}
          title="Servers"
        >
          <Icon name="globe" />
        </button>
        {showServerMenu && (
          <>
            <button
              className="server-menu__backdrop"
              type="button"
              aria-label="Close server menu"
              onClick={() => setShowServerMenu(false)}
            />
            <div className="server-menu" role="dialog" aria-label="Servers">
              <ServerPicker
                current={serverUrl}
                onSelect={(origin) => {
                  onChangeServer(origin)
                  setShowServerMenu(false)
                }}
              />
            </div>
          </>
        )}
        <div className="auth-card">
          <div className="brand auth-brand">
            <span className="brand-mark"><JestyLogo size={30} /></span>
          </div>
          <h1>{mode === 'login' ? 'Sign in' : 'Create account'}</h1>

          <div className="auth-tabs" role="tablist" aria-label="Account options">
            <button
              type="button"
              role="tab"
              aria-selected={mode === 'login'}
              className={mode === 'login' ? 'auth-tab auth-tab--active' : 'auth-tab'}
              onClick={() => setMode('login')}
            >
              Sign in
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={mode === 'register'}
              className={mode === 'register' ? 'auth-tab auth-tab--active' : 'auth-tab'}
              onClick={() => setMode('register')}
            >
              Create account
            </button>
          </div>

          <form className="auth-form" onSubmit={handleSubmit}>
            <label htmlFor="username">
              {mode === 'login' ? 'Username or email' : 'Username'}
            </label>
            <input
              autoComplete="username"
              autoFocus
              id="username"
              name="username"
              onChange={(event) => setUsername(event.target.value)}
              placeholder="Your username"
              required
              value={username}
            />
            {mode === 'register' && (
              <>
                <label htmlFor="email">Email</label>
                <input
                  autoComplete="email"
                  id="email"
                  maxLength={254}
                  name="email"
                  onChange={(event) => setEmail(event.target.value)}
                  placeholder="you@example.com"
                  required
                  type="email"
                  value={email}
                />
                {requiresInvite && (
                  <>
                    <label htmlFor="invite-code">Invite code</label>
                    <input
                      autoCapitalize="characters"
                      autoComplete="off"
                      id="invite-code"
                      name="invite-code"
                      onChange={(event) => setInviteCode(event.target.value)}
                      placeholder="Ask the server admin for a code"
                      required
                      spellCheck={false}
                      value={inviteCode}
                    />
                  </>
                )}
              </>
            )}
            <label htmlFor="password">Password</label>
            <div className="password-field">
              <input
                autoComplete={mode === 'register' ? 'new-password' : 'current-password'}
                id="password"
                name="password"
                onChange={(event) => setPassword(event.target.value)}
                placeholder={mode === 'register' ? 'At least 12 characters' : 'Your password'}
                required
                type={showPassword ? 'text' : 'password'}
                value={password}
                minLength={mode === 'register' ? 12 : undefined}
              />
              <button
                className="password-field__toggle"
                type="button"
                onClick={() => setShowPassword((value) => !value)}
                aria-label={showPassword ? 'Hide password' : 'Show password'}
                aria-pressed={showPassword}
                title={showPassword ? 'Hide password' : 'Show password'}
              >
                <Icon name={showPassword ? 'eyeOff' : 'eye'} size={17} />
              </button>
            </div>
            {registrationClosed && (
              <p className="form-error" role="alert">
                Registration is closed on this server.
              </p>
            )}
            {error && <p className="form-error" role="alert">{error}</p>}
            <button
              className="primary-button auth-submit"
              disabled={busy || registrationClosed}
              type="submit"
            >
              {busy ? 'Please wait…' : mode === 'login' ? 'Sign in' : 'Create account'}
            </button>
          </form>
        </div>
      </section>
    </main>
  )
}

function needsInitialServerSetup(serverUrl: string, isDesktop: boolean): boolean {
  if (getSavedServers().length > 0) return false
  // The desktop shell has no server of its own (the web build can rely on the
  // origin it was opened from), so its first screen is the server setup.
  return isDesktop || serverUrl !== ''
}
