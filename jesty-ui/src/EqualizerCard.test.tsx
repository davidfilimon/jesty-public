import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { EqualizerCard } from './EqualizerCard'
import { equalizerPresetById, readEqualizerSettings, writeEqualizerSettings } from './equalizerSettings'
import { readHeadphoneCorrectionSettings } from './headphoneCorrection'
import { readCustomEqualizerPresets } from './customEqualizerPresets'
import { outputDeviceKey, readDeviceEqualizerProfile } from './deviceEqualizer'
import { headphoneProfileById } from './headphoneProfiles'

describe('EqualizerCard', () => {
  beforeEach(() => {
    localStorage.clear()
  })

  afterEach(() => {
    cleanup()
    delete (window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__
    vi.unstubAllGlobals()
  })

  it('starts disabled and enables the controls from the toggle', () => {
    render(<EqualizerCard />)
    expect(screen.getByRole('heading', { name: 'Equalizer' })).toBeTruthy()
    const toggle = screen.getByLabelText('Enable equalizer') as HTMLInputElement
    expect(toggle.checked).toBe(false)
    expect((screen.getByLabelText(/High mids/) as HTMLInputElement).disabled).toBe(true)
    expect((screen.getByRole('combobox', { name: 'Equalizer preset' }) as HTMLButtonElement).disabled)
      .toBe(true)

    fireEvent.click(toggle)
    expect(readEqualizerSettings().enabled).toBe(true)
    expect((screen.getByLabelText(/High mids/) as HTMLInputElement).disabled).toBe(false)
    expect((screen.getByRole('combobox', { name: 'Equalizer preset' }) as HTMLButtonElement).disabled)
      .toBe(false)
  })

  it('applies a preset curve and preamp', () => {
    writeEqualizerSettings({ ...readEqualizerSettings(), enabled: true })
    render(<EqualizerCard />)
    fireEvent.click(screen.getByRole('combobox', { name: 'Equalizer preset' }))
    fireEvent.click(screen.getByRole('option', { name: 'Bass boost' }))

    const settings = readEqualizerSettings()
    const preset = equalizerPresetById('bassBoost')!
    expect(settings.preset).toBe('bassBoost')
    expect(settings.gains).toEqual([...preset.gains])
    expect(settings.preampDb).toBe(preset.preampDb)
    expect(screen.getAllByText('+5 dB').length).toBeGreaterThan(0)
    expect(screen.getByText('-4 dB')).toBeTruthy()
  })

  it('switches to Custom when a band or preamp is edited', () => {
    writeEqualizerSettings({
      enabled: true,
      preset: 'flat',
      gains: Array(10).fill(0),
      preampDb: 0,
    })
    render(<EqualizerCard />)

    fireEvent.change(screen.getByLabelText(/High mids/), { target: { value: '4' } })
    let settings = readEqualizerSettings()
    expect(settings.preset).toBe('custom')
    expect(settings.gains[5]).toBe(4)
    expect(screen.getByRole('combobox', { name: 'Equalizer preset' }).textContent).toContain('Custom')

    fireEvent.change(screen.getByLabelText('Preamp'), { target: { value: '-6' } })
    settings = readEqualizerSettings()
    expect(settings.preset).toBe('custom')
    expect(settings.preampDb).toBe(-6)
  })

  it('auto-selects a detected headphone profile', async () => {
    ;(window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__ = true
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(
      new Response(JSON.stringify({ name: 'WH-1000XM5' }), { status: 200 }),
    ))
    render(<EqualizerCard />)

    const deviceKey = outputDeviceKey({ id: null, name: 'WH-1000XM5' })
    await waitFor(() => {
      expect(readDeviceEqualizerProfile(deviceKey).headphone).toEqual({
        enabled: false,
        profileId: 'oratory1990-over-ear-sony-wh-1000xm5',
        profileSource: 'auto',
      })
    })
    const toggle = screen.getByLabelText('Use headphone correction') as HTMLInputElement
    expect(toggle.disabled).toBe(false)
    fireEvent.click(toggle)
    expect(readDeviceEqualizerProfile(deviceKey).headphone.enabled).toBe(true)
  })

  it('saves, reuses and deletes a custom preset', () => {
    writeEqualizerSettings({
      enabled: true,
      preset: 'flat',
      gains: Array(10).fill(0),
      preampDb: 0,
    })
    render(<EqualizerCard />)
    fireEvent.change(screen.getByLabelText(/High mids/), { target: { value: '4' } })
    fireEvent.click(screen.getByRole('button', { name: 'Save as preset' }))
    fireEvent.change(screen.getByLabelText('Preset name'), { target: { value: 'Warm' } })
    fireEvent.click(screen.getByRole('button', { name: 'Save' }))

    const saved = readCustomEqualizerPresets()
    expect(saved).toHaveLength(1)
    expect(saved[0].name).toBe('Warm')
    expect(saved[0].gains[5]).toBe(4)
    expect(screen.getByRole('combobox', { name: 'Equalizer preset' }).textContent)
      .toContain('Warm')

    fireEvent.click(screen.getByRole('combobox', { name: 'Equalizer preset' }))
    fireEvent.click(screen.getByRole('option', { name: 'Bass boost' }))
    expect(readEqualizerSettings().gains[0]).toBe(5)
    fireEvent.click(screen.getByRole('combobox', { name: 'Equalizer preset' }))
    fireEvent.click(screen.getByRole('option', { name: 'Warm' }))
    expect(readEqualizerSettings().gains[5]).toBe(4)
    expect(readEqualizerSettings().gains[0]).toBe(0)

    fireEvent.click(screen.getByRole('button', { name: 'Delete preset' }))
    expect(readCustomEqualizerPresets()).toEqual([])
    expect(readEqualizerSettings().preset).toBe('custom')
    expect(readEqualizerSettings().gains[5]).toBe(4)
  })

  it('selects a headphone model, applies its curve and toggles back', () => {
    render(<EqualizerCard />)
    const headphoneToggle = screen.getByLabelText('Use headphone correction') as HTMLInputElement
    expect(headphoneToggle.disabled).toBe(true)

    fireEvent.change(screen.getByLabelText('Search headphones'), { target: { value: 'HD 650' } })
    fireEvent.click(screen.getByRole('button', { name: /Sennheiser HD 650/ }))
    expect(readHeadphoneCorrectionSettings()).toEqual({
      enabled: false,
      profileId: 'oratory1990-over-ear-sennheiser-hd-650',
      profileSource: 'manual',
    })
    expect(headphoneToggle.disabled).toBe(false)

    fireEvent.click(headphoneToggle)
    expect(readHeadphoneCorrectionSettings().enabled).toBe(true)
    expect(readEqualizerSettings().enabled).toBe(true)
    expect((screen.getByLabelText('Enable equalizer') as HTMLInputElement).disabled).toBe(true)
    expect(screen.getByRole('combobox', { name: 'Equalizer preset' }).textContent)
      .toContain('Headphone: Sennheiser HD 650')

    const profile = headphoneProfileById.get('oratory1990-over-ear-sennheiser-hd-650')!
    const bassBand = screen.getByLabelText(/^Sub-bass/) as HTMLInputElement
    expect(bassBand.disabled).toBe(true)
    expect(bassBand.value).toBe(String(profile.gains[0]))
    expect(screen.getByText('+7 dB')).toBeTruthy()

    fireEvent.click(headphoneToggle)
    expect(readHeadphoneCorrectionSettings().enabled).toBe(false)
    const editableBass = screen.getByLabelText(/^Sub-bass/) as HTMLInputElement
    expect(editableBass.disabled).toBe(false)
    expect(editableBass.value).toBe('0')
  })

  it('resets the curve to flat while staying enabled', () => {
    writeEqualizerSettings({
      enabled: true,
      preset: 'rock',
      gains: [...equalizerPresetById('rock')!.gains],
      preampDb: -3,
    })
    render(<EqualizerCard />)
    fireEvent.click(screen.getByRole('button', { name: 'Reset to flat' }))

    expect(readEqualizerSettings()).toEqual({
      enabled: true,
      preset: 'flat',
      gains: Array(10).fill(0),
      preampDb: 0,
    })
  })

  it('drags a band vertically on the equalizer graph and flattens on double-click', () => {
    writeEqualizerSettings({
      enabled: true,
      preset: 'flat',
      gains: Array(10).fill(0),
      preampDb: 0,
    })
    render(<EqualizerCard />)
    const canvas = screen.getByTestId('equalizer-graph-canvas')
    vi.spyOn(canvas, 'getBoundingClientRect').mockReturnValue({
      left: 0,
      top: 0,
      width: 600,
      height: 216,
      right: 600,
      bottom: 216,
      x: 0,
      y: 0,
      toJSON: () => ({}),
    })

    // First band center is x = 30 (5% of 600). Top usable edge is y = 22 (+12 dB).
    fireEvent.pointerDown(canvas, { button: 0, clientX: 30, clientY: 22, pointerId: 1 })
    expect(readEqualizerSettings().gains[0]).toBe(12)
    expect(readEqualizerSettings().preset).toBe('custom')

    // Drag down to the bottom usable edge (y = 194 -> -12 dB).
    fireEvent.pointerMove(canvas, { clientX: 30, clientY: 194, pointerId: 1 })
    fireEvent.pointerUp(canvas, { clientX: 30, clientY: 194, pointerId: 1 })
    expect(readEqualizerSettings().gains[0]).toBe(-12)

    // Double-clicking the same band resets it back to 0 dB.
    fireEvent.doubleClick(canvas, { clientX: 30, clientY: 108 })
    expect(readEqualizerSettings().gains[0]).toBe(0)
  })
})
