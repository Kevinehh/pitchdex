import { queryOptions, useMutation, useQuery, useQueryClient } from "@tanstack/react-query"
import { ApiError, api, sendToSignIn, succeed, unwrap } from "@/lib/api/client"
import { queryKeys } from "@/lib/api/queryKeys"
import { forgetSavedSession, readSavedSession } from "../savedSession"
import type {
  ChangePasswordInput,
  ResetPasswordInput,
  Session,
  SignInInput,
  SignUpInput,
  UpdateProfileInput,
} from "../types"

/**
 * Who is signed in. Fails with a 401 when nobody is, which the route loaders act on. Starts from
 * the session saved on this device, if there is one, and checks it with the server straight away.
 */
export const sessionQuery = queryOptions({
  queryKey: queryKeys.session,
  queryFn: async ({ signal }) => {
    try {
      return await unwrap(api.GET("/api/auth/session", { signal }))
    } catch (error) {
      // Signed out on the server, by expiry or from another browser. If the app went by the saved
      // copy, it is showing signed-in pages, so the founder goes to sign in.
      if (error instanceof ApiError && error.status === 401 && forgetSavedSession()) {
        sendToSignIn()
      }
      throw error
    }
  },
  initialData: readSavedSession,
  // The saved copy counts as out of date, so it is checked with the server as soon as it's used.
  initialDataUpdatedAt: 0,
  staleTime: 5 * 60_000,
  retry: false,
})

/** The signed-in founder. Protected pages only render once the loader has it. */
export function useSession() {
  return useQuery(sessionQuery)
}

/**
 * After signing in or up, nothing cached from a previous session may show, so the cache
 * starts over with just the new session in it.
 */
function useStartSession() {
  const queryClient = useQueryClient()
  return (session: Session) => {
    queryClient.clear()
    queryClient.setQueryData(queryKeys.session, session)
  }
}

export function useSignIn() {
  const start = useStartSession()
  return useMutation({
    mutationFn: (body: SignInInput) => unwrap(api.POST("/api/auth/sign-in", { body })),
    onSuccess: start,
  })
}

export function useSignUp() {
  const start = useStartSession()
  return useMutation({
    mutationFn: (body: SignUpInput) => unwrap(api.POST("/api/auth/sign-up", { body })),
    onSuccess: start,
  })
}

/** Ends the session and forgets everything cached for it. */
export function useSignOut() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: () => succeed(api.POST("/api/auth/sign-out")),
    onSuccess: () => {
      // First, so the open page can't read the session back in when it asks for it again.
      forgetSavedSession()
      queryClient.clear()
    },
  })
}

/**
 * Deletes the founder's login for good, with their workspace unless teammates share it. The
 * server signs them out; the app then reloads on the front page, so nothing cached survives and
 * the open page can't refetch its data and be sent to sign in.
 */
export function useDeleteAccount() {
  return useMutation({
    mutationFn: (email: string) =>
      succeed(api.POST("/api/auth/delete-account", { body: { email } })),
    onSuccess: () => {
      forgetSavedSession()
      window.location.replace("/")
    },
  })
}

export function useUpdateProfile() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (body: UpdateProfileInput) => unwrap(api.PUT("/api/auth/profile", { body })),
    onSuccess: (session) => queryClient.setQueryData(queryKeys.session, session),
  })
}

export function useChangePassword() {
  return useMutation({
    mutationFn: (body: ChangePasswordInput) =>
      succeed(api.POST("/api/auth/change-password", { body })),
  })
}

export function useForgotPassword() {
  return useMutation({
    mutationFn: (email: string) =>
      succeed(api.POST("/api/auth/forgot-password", { body: { email } })),
  })
}

export function useResetPassword() {
  return useMutation({
    mutationFn: (body: ResetPasswordInput) =>
      succeed(api.POST("/api/auth/reset-password", { body })),
  })
}
