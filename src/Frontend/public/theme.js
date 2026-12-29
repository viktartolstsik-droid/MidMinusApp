(function () {
  var key = 'midminus-theme'
  var stored = null
  try {
    stored = localStorage.getItem(key)
  } catch {
    stored = null
  }
  var theme =
    stored === 'dark' || stored === 'light'
      ? stored
      : window.matchMedia('(prefers-color-scheme: dark)').matches
        ? 'dark'
        : 'light'
  document.documentElement.setAttribute('data-theme', theme)
})()
