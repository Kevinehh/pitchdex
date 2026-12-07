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
import { useDisconnectAccount } from "../hooks/useAccounts"
import type { Account } from "../types"
import styles from "./ChannelAccounts.module.css"

/**
 * Disconnects an account after the founder confirms. One the provider already dropped is only
 * removed from the list, so the button says Remove.
 */
export function DisconnectAccountDialog({ account }: { account: Account }) {
  const disconnect = useDisconnectAccount()
  const gone = account.status === "Disconnected"
  const verb = gone ? "Remove" : "Disconnect"
  const kind = account.channel === "Email" ? "mailbox" : "LinkedIn account"

  return (
    <Dialog onOpenChange={(open) => !open && disconnect.reset()}>
      <DialogTrigger render={<Button size="sm" variant="ghost" />}>{verb}</DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>
            {verb} {account.displayName}?
          </DialogTitle>
          <DialogDescription>
            {gone
              ? `This ${kind} is already unlinked from our messaging provider. `
              : `Pitchdex stops sending from this ${kind} and unlinks it from our messaging provider. `}
            Its messages are removed from your Inbox, and campaigns that send from it wait until you
            choose another account.
          </DialogDescription>
        </DialogHeader>

        {disconnect.isError && (
          <p role="alert" className={styles.error}>
            {disconnect.error.message}
          </p>
        )}

        <DialogFooter>
          <DialogClose render={<Button variant="outline" />}>Cancel</DialogClose>
          <Button
            variant="destructive"
            disabled={disconnect.isPending}
            onClick={() => disconnect.mutate(account.id)}
          >
            {disconnect.isPending ? (gone ? "Removing…" : "Disconnecting…") : `${verb} ${kind}`}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
