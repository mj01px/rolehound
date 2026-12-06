import { useEffect, useMemo, useState, type ReactNode } from 'react'
import { useSearchParams } from 'react-router'
import { DockContext, type Dock, type DockTarget } from './dock'

/**
 * Holds the Mensagens bar's state for the whole app. A link with ?conversa=<username>
 * (from a notification or the Telegram) opens that conversation on arrival.
 */
export function DockProvider({ children }: { children: ReactNode }) {
  const [open, setOpen] = useState(false)
  const [target, setTarget] = useState<DockTarget | null>(null)
  const [params, setParams] = useSearchParams()
  const asked = params.get('conversa')

  // A new ?conversa= opens that conversation during render; the effect only cleans the address.
  const [handled, setHandled] = useState<string | null>(null)
  if (asked && asked !== handled) {
    setHandled(asked)
    setTarget(asked)
    setOpen(true)
  }

  useEffect(() => {
    if (!asked) return
    setParams(
      (current) => {
        current.delete('conversa')
        return current
      },
      { replace: true },
    )
  }, [asked, setParams])

  const dock = useMemo<Dock>(
    () => ({
      open,
      target,
      show: (next) => {
        setTarget(next ?? null)
        setOpen(true)
      },
      back: () => setTarget(null),
      collapse: () => setOpen(false),
      toggle: () => setOpen((value) => !value),
    }),
    [open, target],
  )

  return <DockContext.Provider value={dock}>{children}</DockContext.Provider>
}
