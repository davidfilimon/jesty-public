import { beforeEach, describe, expect, it, vi } from 'vitest'
import {
  forgetServer,
  getRememberedUsername,
  getSavedServers,
  getServerName,
  normalizeServerUrl,
  rememberServer,
  rememberUsername,
  setServerName,
  setServerUrl,
} from './serverUrl'

describe('normalizeServerUrl', () => {
  it('adds http:// for local addresses and strips paths and trailing slashes', () => {
    expect(normalizeServerUrl('localhost:5080')).toBe('http://localhost:5080')
    expect(normalizeServerUrl('192.168.1.10:5080')).toBe('http://192.168.1.10:5080')
    expect(normalizeServerUrl('studio.local:5080')).toBe('http://studio.local:5080')
    expect(normalizeServerUrl(' https://music.example.com/app/ ')).toBe('https://music.example.com')
  })

  it('uses https for public domains without an explicit port, even if http was typed', () => {
    expect(normalizeServerUrl('music.example.com')).toBe('https://music.example.com')
    expect(normalizeServerUrl('http://music.example.com')).toBe('https://music.example.com')
    expect(normalizeServerUrl('http://raspberrypi.tail8846d5.ts.net')).toBe('https://raspberrypi.tail8846d5.ts.net')
  })

  it('keeps an explicit port or local host on http', () => {
    expect(normalizeServerUrl('http://music.example.com:5080')).toBe('http://music.example.com:5080')
    expect(normalizeServerUrl('http://localhost')).toBe('http://localhost')
    expect(normalizeServerUrl('http://10.0.0.5')).toBe('http://10.0.0.5')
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

  it('stores and clears a custom name for each server', () => {
    rememberServer('http://a.example')
    rememberServer('http://b.example')

    setServerName('http://a.example', 'Home server')
    setServerName('http://b.example', '  Studio  ')

    expect(getServerName('http://a.example')).toBe('Home server')
    expect(getServerName('http://b.example')).toBe('Studio')

    setServerName('http://a.example', '')

    expect(getServerName('http://a.example')).toBe('')
    expect(getServerName('http://b.example')).toBe('Studio')
  })

  it('drops the custom name together with the server', () => {
    rememberServer('http://a.example')
    setServerName('http://a.example', 'Home server')

    forgetServer('http://a.example')

    expect(getServerName('http://a.example')).toBe('')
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
