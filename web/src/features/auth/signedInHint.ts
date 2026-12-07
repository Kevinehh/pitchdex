/**
 * Whether this browser was signed in the last time the session was checked. The session cookie
 * can't be read from JavaScript, so the front page uses this to decide whether to wait for the
 * check: a returning founder goes straight to their dashboard, and anyone else sees the page at
 * once. A wrong guess only costs a moment either way.
 */
const key = "pitchdex.signedIn"

export function wasSignedIn(): boolean {
  try {
    return localStorage.getItem(key) === "1"
  } catch {
    return false
  }
}

export function rememberSignedIn(signedIn: boolean) {
  try {
    if (signedIn) {
      localStorage.setItem(key, "1")
    } else {
      localStorage.removeItem(key)
    }
  } catch {
    // Storage is off: the front page just never waits.
  }
}
