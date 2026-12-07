import styles from "./AppLoading.module.css"

/**
 * Shown on first load while the first page's code downloads and its loader runs. It stays
 * invisible for half a second (see the CSS), so it only appears when loading is slow.
 */
export function AppLoading() {
  return (
    <div className={styles.loading} role="status">
      Loading Pitchdex…
    </div>
  )
}
