/**
 * Platform hint for the few styles that differ between operating systems: the
 * Windows and Linux webviews flatten backdrop blurs and paint native
 * scrollbars, so the CSS needs to know where it is running.
 */
const agent = typeof navigator === 'undefined' ? '' : navigator.userAgent

const platform = /Windows/i.test(agent)
  ? 'windows'
  : /Linux/i.test(agent) && !/Android/i.test(agent) ? 'linux' : 'other'

if (typeof document !== 'undefined') {
  document.documentElement.dataset.os = platform
}
