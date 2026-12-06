import { createContext, useContext } from 'react'

/** Who the open conversation is with: the assistant, or a friend's username. */
export type DockTarget = 'assistant' | string

export interface Dock {
  open: boolean
  target: DockTarget | null
  /** Opens the bar, on a conversation when one is given, else on the list. */
  show: (target?: DockTarget) => void
  /** Back from a conversation to the list. */
  back: () => void
  collapse: () => void
  toggle: () => void
}

export const DockContext = createContext<Dock | null>(null)

export function useDock(): Dock {
  const dock = useContext(DockContext)
  if (!dock) throw new Error('useDock needs a DockProvider above it.')
  return dock
}
