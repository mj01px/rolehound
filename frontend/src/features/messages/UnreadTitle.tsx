import { useEffect } from 'react'

/** "(2) Rolehound" in the tab's title while there are messages to read. Renders nothing. */
export function UnreadTitle({ unread }: { unread: number }) {
  useEffect(() => {
    const base = document.title.replace(/^\(\d+\+?\)\s*/, '')
    document.title = unread > 0 ? `(${unread > 99 ? '99+' : unread}) ${base}` : base
  }, [unread])
  return null
}
