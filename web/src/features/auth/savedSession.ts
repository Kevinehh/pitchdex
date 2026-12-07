import { hashKey, type QueryClient } from "@tanstack/react-query"
import { queryKeys } from "@/lib/api/queryKeys"
import type { Session } from "./types"

/**
 * The session as this device last saw it. The session cookie can't be read from JavaScript, so
 * without this copy every page would wait for the server before showing anything. With it, a
 * returning founder's pages show at once and the server is asked in the background; its answer
 * always wins. It holds who is signed in and their workspace, nothing secret, and it is removed
 * on log-out or as soon as the server says nobody is signed in.
 */
const key = "pitchdex.session"

/** Set by the previous release, which saved only that someone was signed in. */
const earlierKey = "pitchdex.signedIn"

const sessionHash = hashKey(queryKeys.session)

export function readSavedSession(): Session | undefined {
  try {
    const saved = localStorage.getItem(key)
    return saved ? (JSON.parse(saved) as Session) : undefined
  } catch {
    return undefined
  }
}

/**
 * Whether someone was signed in on this browser last time. True without a saved session only for
 * a browser last used before sessions were saved: the front page then waits for the server once.
 */
export function wasSignedIn(): boolean {
  try {
    return localStorage.getItem(key) !== null || localStorage.getItem(earlierKey) === "1"
  } catch {
    return false
  }
}

/**
 * Removes the saved session. Says whether there was one, which means the app has been showing
 * signed-in pages without waiting for the server.
 */
export function forgetSavedSession(): boolean {
  try {
    const hadOne = localStorage.getItem(key) !== null
    localStorage.removeItem(key)
    localStorage.removeItem(earlierKey)
    return hadOne
  } catch {
    return false
  }
}

/**
 * Keeps the saved copy in step with the session in the cache, however it changes: an answer from
 * the server, signing in, finishing the welcome survey, dismissing a tip.
 */
export function saveSessionChanges(queryClient: QueryClient) {
  return queryClient.getQueryCache().subscribe((event) => {
    if (
      event.type !== "updated" ||
      event.action.type !== "success" ||
      event.query.queryHash !== sessionHash
    ) {
      return
    }
    const session = event.query.state.data as Session | undefined
    if (!session) {
      return
    }
    try {
      localStorage.setItem(key, JSON.stringify(session))
      localStorage.removeItem(earlierKey)
    } catch {
      // Storage is off or full: pages wait for the server instead.
    }
  })
}
