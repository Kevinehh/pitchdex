import { StrictMode } from "react"
import { createRoot } from "react-dom/client"
import { App } from "@/app/App"
import { saveSessionChanges } from "@/features/auth"
import { queryClient } from "@/lib/queryClient"
import { watchTheme } from "@/lib/theme"
import "./index.css"

watchTheme()
saveSessionChanges(queryClient)

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <App />
  </StrictMode>,
)
