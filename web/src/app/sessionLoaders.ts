import { redirect, type LoaderFunctionArgs } from "react-router"
import { sessionQuery, wasSignedIn } from "@/features/auth"
import { ApiError } from "@/lib/api/client"
import { queryClient } from "@/lib/queryClient"

/**
 * The session, for the loaders below. A founder whose session is saved on this device gets it at
 * once and it is checked with the server in the background; anyone else waits for the server.
 */
function currentSession() {
  return queryClient.ensureQueryData({ ...sessionQuery, revalidateIfStale: true })
}

/**
 * Runs before any signed-in page: no session, no page. The founder goes to sign in and
 * comes back here afterwards.
 */
export async function requireSession({ request }: LoaderFunctionArgs) {
  try {
    return await currentSession()
  } catch (error) {
    if (error instanceof ApiError && error.status === 401) {
      const url = new URL(request.url)
      throw redirect(`/sign-in?next=${encodeURIComponent(url.pathname + url.search)}`)
    }
    throw error
  }
}

/** The app itself waits until the founder has answered or skipped the welcome survey. */
export async function requireOnboarded(args: LoaderFunctionArgs) {
  const session = await requireSession(args)
  if (!session.workspace.onboardedAt) {
    throw redirect("/welcome")
  }
  return session
}

/** The welcome survey is asked once; afterwards its address goes to the dashboard. */
export async function requireNotOnboarded(args: LoaderFunctionArgs) {
  const session = await requireSession(args)
  if (session.workspace.onboardedAt) {
    throw redirect("/dashboard")
  }
  return session
}

/**
 * The front page. A browser that was signed in last time goes straight to the dashboard, before
 * the front page ever shows. Anyone else sees the page at once while the check runs in the
 * background; the page moves on by itself if they turn out to be signed in after all.
 */
export function frontPage() {
  if (wasSignedIn()) {
    return redirectIfSignedIn()
  }
  void queryClient.prefetchQuery(sessionQuery)
  return null
}

/** Sign-in and sign-up skip straight to the app for someone already signed in. */
export async function redirectIfSignedIn() {
  try {
    await currentSession()
  } catch {
    return null
  }
  return redirect("/dashboard")
}
