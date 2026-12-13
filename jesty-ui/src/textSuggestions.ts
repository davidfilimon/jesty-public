/**
 * Turns off the native text helpers the webview draws over a field: saved-value
 * autocomplete, autocorrect, automatic capitalisation and spell-check squiggles.
 * The app has its own search and suggestions, and the native dropdowns cover the
 * content right above the caret on every text bar.
 */
const textFields = 'input, textarea, [contenteditable="true"]'

function silenceField(field: Element): void {
  if (!(field instanceof HTMLElement)) return
  field.setAttribute('autocomplete', 'off')
  field.setAttribute('autocorrect', 'off')
  field.setAttribute('autocapitalize', 'off')
  field.setAttribute('spellcheck', 'false')
}

/** Applies the flags to the fields under `root` (the root itself included). */
export function silenceTextSuggestions(root: ParentNode): void {
  if (root instanceof Element && root.matches(textFields)) {
    silenceField(root)
  }
  root.querySelectorAll(textFields).forEach(silenceField)
}

/**
 * Covers the whole document and keeps watching, because dialogs, search forms
 * and editors mount long after the first render.
 */
export function watchTextSuggestions(): () => void {
  silenceTextSuggestions(document)
  const observer = new MutationObserver((mutations) => {
    mutations.forEach((mutation) => {
      mutation.addedNodes.forEach((node) => {
        if (node instanceof Element) silenceTextSuggestions(node)
      })
    })
  })
  observer.observe(document.documentElement, { childList: true, subtree: true })
  return () => observer.disconnect()
}
