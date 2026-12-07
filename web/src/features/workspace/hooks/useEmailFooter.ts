import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"
import { api, unwrap } from "@/lib/api/client"
import { queryKeys } from "@/lib/api/queryKeys"

export function useEmailFooter() {
  return useQuery({
    queryKey: queryKeys.emailFooter,
    queryFn: ({ signal }) => unwrap(api.GET("/api/settings/email-footer", { signal })),
  })
}

export function useUpdateEmailFooter() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (postalAddress: string) =>
      unwrap(api.PUT("/api/settings/email-footer", { body: { postalAddress } })),
    onSuccess: (saved) => queryClient.setQueryData(queryKeys.emailFooter, saved),
  })
}
