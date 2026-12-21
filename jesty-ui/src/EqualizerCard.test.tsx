import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it } from 'vitest'
import { EqualizerCard } from './EqualizerCard'
import { equalizerPresetById, readEqualizerSettings, writeEqualizerSettings } from './equalizerSettings'

describe('EqualizerCard', () => {
  beforeEach(() => {
    localStorage.clear()
  })

  afterEach(() => {
    cleanup()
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
})
