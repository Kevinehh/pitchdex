import { useQuery } from "@tanstack/react-query"
import { Navigate } from "react-router"
import { sessionQuery } from "@/features/auth"
import { Landing } from "@/features/landing"

/**
 * The public front page, for people who aren't signed in. It shows before the session check
 * finishes (see the route's loader); a founder who turns out to be signed in moves on to their
 * dashboard.
 */
export default function LandingPage() {
  // Only listens: the loader has already started the check.
  const { data: session } = useQuery({ ...sessionQuery, enabled: false })

  if (session) {
    return <Navigate to="/dashboard" replace />
  }

  return (
    <>
      <title>Pitchdex | Book VC meetings on autopilot</title>
      <Landing />
    </>
  )
}
