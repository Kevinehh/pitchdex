import { useState } from "react"
import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogClose,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
  DialogTrigger,
} from "@/components/ui/dialog"
import { Field, FieldLabel } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { ApiError } from "@/lib/api/client"
import { useDeleteAccount, useSession } from "../hooks/useSession"
import styles from "./AuthForm.module.css"

/**
 * Deletes the founder's Pitchdex account. They type their email to confirm, so a stray click
 * can't do it; the server checks it too.
 */
export function DeleteAccountDialog() {
  const session = useSession()
  const remove = useDeleteAccount()
  const [typed, setTyped] = useState("")
  const email = session.data?.user.email ?? ""
  const confirmed = email !== "" && typed.trim().toLowerCase() === email.toLowerCase()
  const error =
    remove.error instanceof ApiError
      ? (remove.error.fieldErrors.email?.[0] ?? remove.error.message)
      : remove.error?.message

  return (
    <Dialog
      onOpenChange={(open) => {
        if (!open) {
          remove.reset()
          setTyped("")
        }
      }}
    >
      <DialogTrigger render={<Button variant="destructive" />}>Delete account</DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Delete your Pitchdex account?</DialogTitle>
          <DialogDescription>
            This can&apos;t be undone. Your login and your workspace are deleted, with its leads,
            campaigns, messages and meetings. Your LinkedIn and email accounts are disconnected from
            Pitchdex, but stay yours.
          </DialogDescription>
        </DialogHeader>

        <Field data-invalid={!!error}>
          <FieldLabel htmlFor="delete-account-email">
            <span>
              Type <strong>{email}</strong> to confirm
            </span>
          </FieldLabel>
          <Input
            id="delete-account-email"
            type="email"
            autoComplete="off"
            spellCheck={false}
            value={typed}
            aria-invalid={!!error}
            onChange={(event) => setTyped(event.target.value)}
          />
        </Field>

        {error && (
          <p role="alert" className={styles.error}>
            {error}
          </p>
        )}

        <DialogFooter>
          <DialogClose render={<Button variant="outline" />}>Cancel</DialogClose>
          <Button
            variant="destructive"
            disabled={!confirmed || remove.isPending}
            onClick={() => remove.mutate(typed.trim())}
          >
            {remove.isPending ? "Deleting…" : "Delete my account"}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
