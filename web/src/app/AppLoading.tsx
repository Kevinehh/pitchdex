import { useState, type CSSProperties } from "react"
import { BrandMark } from "@/components/common/BrandMark"

/**
 * The loading screen: the Pitchdex mark over a progress bar. index.html shows the same screen
 * while the app's code downloads, and this one takes over while the first page's code and data
 * load. Its styles live in index.html, so that copy has them before anything else arrives.
 *
 * Nothing reports real progress, so the bar fills quickly at first and then slows down. Both
 * copies are timed from when the page started loading, so the bar carries on where the other
 * left off, and the screen stays invisible for the first half second, so a fast load never
 * shows it.
 */
export function AppLoading() {
  const [since] = useState(() => `${-Math.round(performance.now())}ms`)

  return (
    <div className="boot" role="status" style={{ "--since": since } as CSSProperties}>
      <span className="boot-brand" aria-hidden>
        <BrandMark size="lg" />
        Pitchdex
      </span>
      <span className="boot-track" aria-hidden>
        <span className="boot-fill" />
      </span>
      <span className="boot-label">Loading Pitchdex…</span>
    </div>
  )
}
