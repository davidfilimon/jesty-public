import { afterEach, describe, expect, it } from 'vitest'
import { silenceTextSuggestions, watchTextSuggestions } from './textSuggestions'

const fieldsIn = () =>
  Array.from(document.querySelectorAll('input, textarea, [contenteditable="true"]'))

describe('text suggestions', () => {
  afterEach(() => {
    document.body.innerHTML = ''
  })

  it('turns the native helpers off on existing fields', () => {
    document.body.innerHTML = [
      '<input type="search" />',
      '<input type="email" />',
      '<textarea></textarea>',
      '<div contenteditable="true"></div>',
    ].join('')

    silenceTextSuggestions(document)

    const fields = fieldsIn()
    expect(fields).toHaveLength(4)
    for (const field of fields) {
      expect(field.getAttribute('autocomplete')).toBe('off')
      expect(field.getAttribute('autocorrect')).toBe('off')
      expect(field.getAttribute('autocapitalize')).toBe('off')
      expect(field.getAttribute('spellcheck')).toBe('false')
    }
  })

  it('covers fields mounted after the watcher starts', async () => {
    const stop = watchTextSuggestions()
    try {
      const input = document.createElement('input')
      document.body.appendChild(input)
      await new Promise((resolve) => setTimeout(resolve, 0))

      expect(input.getAttribute('autocomplete')).toBe('off')
      expect(input.getAttribute('autocorrect')).toBe('off')
      expect(input.getAttribute('autocapitalize')).toBe('off')
      expect(input.getAttribute('spellcheck')).toBe('false')
    } finally {
      stop()
    }
  })
})
