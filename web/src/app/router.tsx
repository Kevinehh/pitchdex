import type { ComponentType } from "react"
import { createBrowserRouter } from "react-router"
import { AppLoading } from "@/app/AppLoading"
import { RouteError } from "@/app/RouteError"
import {
  frontPage,
  redirectIfSignedIn,
  requireNotOnboarded,
  requireOnboarded,
} from "@/app/sessionLoaders"
import { AppLayout } from "@/layouts/AppLayout"
import { AuthLayout } from "@/layouts/AuthLayout"

// Each page is its own chunk, downloaded the first time someone opens it.
const page = (load: () => Promise<{ default: ComponentType }>) => async () => ({
  Component: (await load()).default,
})

export const router = createBrowserRouter([
  {
    // The public front page. Someone signed in goes straight to their dashboard; anyone else
    // sees it without waiting for the session check.
    index: true,
    loader: frontPage,
    lazy: page(() => import("@/pages/LandingPage")),
    hydrateFallbackElement: <AppLoading />,
    errorElement: <RouteError />,
  },
  {
    // The legal pages, open to everyone, signed in or not.
    hydrateFallbackElement: <AppLoading />,
    errorElement: <RouteError />,
    children: [
      { path: "privacy", lazy: page(() => import("@/pages/PrivacyPage")) },
      { path: "terms", lazy: page(() => import("@/pages/TermsPage")) },
    ],
  },
  {
    // Signed-out screens. Sign-in and sign-up skip ahead for someone already signed in;
    // the password pages work either way.
    element: <AuthLayout />,
    hydrateFallbackElement: <AppLoading />,
    errorElement: <RouteError />,
    children: [
      {
        loader: redirectIfSignedIn,
        children: [
          { path: "sign-in", lazy: page(() => import("@/pages/SignInPage")) },
          { path: "sign-up", lazy: page(() => import("@/pages/SignUpPage")) },
        ],
      },
      { path: "forgot-password", lazy: page(() => import("@/pages/ForgotPasswordPage")) },
      { path: "reset-password", lazy: page(() => import("@/pages/ResetPasswordPage")) },
    ],
  },
  {
    // The survey straight after sign-up, full screen, before the app's own pages.
    path: "welcome",
    loader: requireNotOnboarded,
    lazy: page(() => import("@/pages/WelcomePage")),
    hydrateFallbackElement: <AppLoading />,
    errorElement: <RouteError />,
  },
  {
    // Everything else needs a signed-in founder who has been through the survey; the loader
    // sends anyone else to sign in, or to the survey.
    element: <AppLayout />,
    loader: requireOnboarded,
    hydrateFallbackElement: <AppLoading />,
    errorElement: <RouteError />,
    children: [
      {
        // Errors inside a page show here, and the sidebar stays usable.
        errorElement: <RouteError />,
        children: [
          { path: "dashboard", lazy: page(() => import("@/pages/DashboardPage")) },
          {
            path: "explore",
            lazy: page(() => import("@/pages/ExplorePage")),
          },
          { path: "campaigns", lazy: page(() => import("@/pages/CampaignsPage")) },
          { path: "campaigns/:id", lazy: page(() => import("@/pages/CampaignPage")) },
          {
            path: "leads",
            lazy: page(() => import("@/pages/LeadsPage")),
          },
          {
            // The open conversation is in the address, so it can be linked to and survives a refresh.
            path: "inbox/:leadId?",
            lazy: page(() => import("@/pages/InboxPage")),
          },
          { path: "calendar", lazy: page(() => import("@/pages/CalendarPage")) },
          { path: "analytics", lazy: page(() => import("@/pages/AnalyticsPage")) },
          { path: "resources", lazy: page(() => import("@/pages/ResourcesPage")) },
          { path: "account", lazy: page(() => import("@/pages/AccountPage")) },
          { path: "settings", lazy: page(() => import("@/pages/SettingsPage")) },
          { path: "*", lazy: page(() => import("@/pages/NotFoundPage")) },
        ],
      },
    ],
  },
])
