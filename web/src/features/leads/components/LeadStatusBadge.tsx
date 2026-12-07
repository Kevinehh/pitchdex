import { Badge } from "@/components/ui/badge"
import { LEAD_STATUS_LABELS, type Lead, type LeadStatus } from "../types"

const variants: Record<LeadStatus, "default" | "secondary" | "outline" | "destructive"> = {
  New: "outline",
  Contacted: "secondary",
  Replied: "default",
  Meeting: "default",
  Passed: "destructive",
  OptedOut: "outline",
}

export function LeadStatusBadge({ status }: { status: Lead["status"] }) {
  if (!status) {
    return null
  }
  return <Badge variant={variants[status]}>{LEAD_STATUS_LABELS[status]}</Badge>
}
