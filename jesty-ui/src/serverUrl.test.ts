import { beforeEach, describe, expect, it, vi } from 'vitest'
import {
  forgetServer,
  getRememberedUsername,
  getSavedServers,
  normalizeServerUrl,
  rememberServer,
  rememberUsername,
  setServerUrl,
} from './serverUrl'

describe('normalizeServerUrl', () => {
  it('adds http:// and strips paths and trailing slashes', () => {
    expect(normalizeServerUrl('localhost:5080')).toBe('http://localhost:5080')
    expect(normalizeServerUrl(' https://music.example.com/app/ ')).toBe('https://music.example.com')
  })

  it('treats an empty value as "same origin"', () => {
    expect(normalizeServerUrl('   ')).toBe('')
  })

  it('rejects non-http schemes and garbage', () => {
    expect(normalizeServerUrl('ftp://example.com')).toBeNull()
    expect(normalizeServerUrl('javascript:alert(1)')).toBeNull()
    expect(normalizeServerUrl('http://')).toBeNull()
  })
})

describe('stored server address', () => {
  it('normalises a legacy scheme-less value when the app loads', async () => {
    localStorage.clear()
    localStorage.setItem('jesty-server-url', 'localhost:5080')
    vi.resetModules()

    const fresh = await import('./serverUrl')

    expect(fresh.getServerUrl()).toBe('http://localhost:5080')
    expect(localStorage.getItem('jesty-server-url')).toBe('http://localhost:5080')
  })
})

describe('saved servers', () => {
  beforeEach(() => {
    localStorage.clear()
    setServerUrl('')
  })

  it('remembers servers most recent first without duplicates', () => {
    rememberServer('http://a.example')
    rememberServer('http://b.example')
    rememberServer('http://a.example')

    expect(getSavedServers()).toEqual(['http://b.example', 'http://a.example'])
  })

  it('ignores the empty "same origin" value', () => {
    rememberServer('')

    expect(getSavedServers()).toEqual([])
  })

  it('forgets a server', () => {
    rememberServer('http://a.example')

    forgetServer('http://a.example')

    expect(getSavedServers()).toEqual([])
  })

  it('remembers the active server when setServerUrl is called', () => {
    setServerUrl('http://a.example')
    setServerUrl('')

    expect(getSavedServers()).toEqual(['http://a.example'])
  })
})

describe('remembered usernames', () => {
  beforeEach(() => {
    localStorage.clear()
  })

  it('remembers a username per server', () => {
    rememberUsername('http://a.example', 'david')
    rememberUsername('http://b.example', 'ana')

    expect(getRememberedUsername('http://a.example')).toBe('david')
    expect(getRememberedUsername('http://b.example')).toBe('ana')
    expect(getRememberedUsername('http://c.example')).toBe('')
  })

  it('ignores an empty username', () => {
    rememberUsername('http://a.example', '')

    expect(getRememberedUsername('http://a.example')).toBe('')
  })
})
