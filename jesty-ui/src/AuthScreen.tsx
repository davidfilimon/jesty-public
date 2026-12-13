import { useEffect, useState, type FormEvent } from 'react'
import {
  forgetServer,
  getRememberedUsername,
  getSavedServers,
  getServerUrl,
  normalizeServerUrl,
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
  const [value, setValue] = useState(getServerUrl())
  const [error, setError] = useState('')
  const normalized = normalizeServerUrl(value)
  const unchanged = normalized === getServerUrl()

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (normalized === null) {
      setError('Enter an address like localhost:5080 or https://music.example.com.')
      return
    }
    setError('')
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
        <button className="primary-button" disabled={unchanged && normalized !== null} type="submit">
          Use server
        </button>
      </div>
      <small>
        {getServerUrl() ? `Connected to ${getServerUrl()}` : 'Leave empty to use the server this page was opened from.'}
      </small>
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
  const [adding, setAdding] = useState(false)

  function select(origin: string) {
    onSelect(origin)
    setServers(getSavedServers())
  }

  function remove(origin: string) {
    forgetServer(origin)
    setServers(getSavedServers())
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
        {options.map((server) => (
          <li
            key={server || 'this-server'}
            className={
              server === current
                ? 'server-picker__item server-picker__item--active'
                : 'server-picker__item'
            }
          >
            <button className="server-picker__select" type="button" onClick={() => select(server)}>
              {server || 'This server'}
            </button>
            {server && (
              <button className="text-button" type="button" onClick={() => remove(server)}>
                Remove
              </button>
            )}
          </li>
        ))}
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
}) {
  const [username, setUsername] = useState(() => getRememberedUsername(serverUrl))
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [showPassword, setShowPassword] = useState(false)
  const [inviteCode, setInviteCode] = useState('')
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

          <ServerPicker current={serverUrl} onSelect={onChangeServer} />
        </div>
      </section>
    </main>
  )
}
