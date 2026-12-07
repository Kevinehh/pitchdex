import { useId, useState, type FormEvent } from "react"
import { Button } from "@/components/ui/button"
import { Field, FieldDescription, FieldError, FieldLabel } from "@/components/ui/field"
import { Textarea } from "@/components/ui/textarea"
import { useEmailFooter, useUpdateEmailFooter } from "../hooks/useEmailFooter"
import { MAX_POSTAL_ADDRESS } from "../schemas"
import type { EmailFooter } from "../types"
import { EmailFooterPreview } from "./EmailFooterPreview"
import styles from "./WorkingHoursSettings.module.css"

/** The postal address in the footer of every campaign email, above the opt-out line. */
export function EmailFooterSettings() {
  const footer = useEmailFooter()

  if (footer.isPending) {
    return <p className={styles.muted}>Loading…</p>
  }

  if (footer.isError) {
    return (
      <p role="alert" className={styles.error}>
        {footer.error.message}
      </p>
    )
  }

  return <EmailFooterEditor saved={footer.data} />
}

function EmailFooterEditor({ saved }: { saved: EmailFooter }) {
  const id = useId()
  const update = useUpdateEmailFooter()
  const [address, setAddress] = useState(saved.postalAddress ?? "")
  const isDirty = address.trim() !== (saved.postalAddress ?? "")
  const tooLong = address.length > MAX_POSTAL_ADDRESS

  const onSubmit = async (event: FormEvent) => {
    event.preventDefault()
    if (tooLong) {
      return
    }
    try {
      const next = await update.mutateAsync(address)
      setAddress(next.postalAddress ?? "")
    } catch {
      // The reason is shown above the button from update.error.
    }
  }

  return (
    <form onSubmit={onSubmit} noValidate className={styles.form}>
      <p className={styles.muted}>
        Every campaign email ends with your postal address and a line that lets investors opt out.
        US anti-spam law (CAN-SPAM) expects both. Anyone who opts out is never emailed through
        Pitchdex again, by you or any other founder. Emails you write by hand from the Inbox are
        sent as written.
      </p>

      <Field data-invalid={tooLong}>
        <FieldLabel htmlFor={`${id}-address`}>Postal address</FieldLabel>
        <Textarea
          id={`${id}-address`}
          value={address}
          rows={3}
          placeholder={"Acme Inc.\n123 Main St, Suite 4\nToronto, ON M5V 1A1, Canada"}
          aria-invalid={tooLong}
          onChange={(event) => setAddress(event.target.value)}
        />
        <FieldDescription>
          Your company&apos;s address, or a PO box. It&apos;s shown on one line.
        </FieldDescription>
        <FieldError
          errors={
            tooLong ? [{ message: `Keep it under ${MAX_POSTAL_ADDRESS} characters` }] : undefined
          }
        />
      </Field>

      <EmailFooterPreview postalAddress={address} optOutPrompt={saved.optOutPrompt} />

      {update.isError && (
        <p role="alert" className={styles.error}>
          {update.error.message}
        </p>
      )}

      <div>
        <Button type="submit" disabled={!isDirty || tooLong || update.isPending}>
          {update.isPending ? "Saving…" : isDirty ? "Save address" : "Saved"}
        </Button>
      </div>
    </form>
  )
}
