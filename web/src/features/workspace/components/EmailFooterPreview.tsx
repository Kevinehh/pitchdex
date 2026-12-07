import { Link } from "react-router"
import { useEmailFooter } from "../hooks/useEmailFooter"
import { oneLineAddress } from "../schemas"
import styles from "./EmailFooterPreview.module.css"

type EmailFooterPreviewProps = {
  postalAddress: string | null | undefined
  optOutPrompt: string
}

/** The lines Pitchdex adds to the end of each campaign email, as the investor sees them. */
export function EmailFooterPreview({ postalAddress, optOutPrompt }: EmailFooterPreviewProps) {
  const address = oneLineAddress(postalAddress)

  return (
    <div className={styles.preview}>
      <span className={styles.label}>Added to the end of each email</span>
      {address ? (
        <span>{address}</span>
      ) : (
        <span className={styles.missing}>Your postal address goes here</span>
      )}
      <span>
        {optOutPrompt} <span className={styles.link}>{`${window.location.origin}/api/u/…`}</span>
      </span>
    </div>
  )
}

/** The footer under an email step in the campaign editor, with a nudge when the address is missing. */
export function CampaignEmailFooter() {
  const footer = useEmailFooter()

  if (!footer.data) {
    return null
  }

  return (
    <div className={styles.stack}>
      <EmailFooterPreview
        postalAddress={footer.data.postalAddress}
        optOutPrompt={footer.data.optOutPrompt}
      />
      {!footer.data.postalAddress && (
        <p className={styles.hint}>
          Add your postal address in{" "}
          <Link to="/settings?tab=email" className={styles.settingsLink}>
            Settings
          </Link>
          . US anti-spam law expects one in cold email.
        </p>
      )}
    </div>
  )
}
