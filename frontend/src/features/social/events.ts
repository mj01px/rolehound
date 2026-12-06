import { useQueryClient } from '@tanstack/react-query'
import { useEffect } from 'react'
import { api } from '../../lib/api'

interface SocialEvents {
  version: number
  messages: number
  requests: number
}

const listeners = new Set<() => void>()

/** Runs `listener` every time something social changes for the person. Returns the unsubscribe. */
export function onSocialChange(listener: () => void) {
  listeners.add(listener)
  return () => {
    listeners.delete(listener)
  }
}

const RETRY_MIN_MS = 2_000
const RETRY_MAX_MS = 30_000

/**
 * Keeps one request waiting on /social/events while the tab is visible. The API answers it as
 * soon as a message arrives or is read, or a friendship changes, and the browser asks again at
 * once: the unread count, the conversation list and the open chat update within a network trip.
 * A hidden tab lets go of the request; coming back asks with the last version, which answers at
 * once when something happened meanwhile.
 */
export function useSocialEvents() {
  const queryClient = useQueryClient()

  useEffect(() => {
    let version: number | null = null
    let controller: AbortController | null = null
    let retry: ReturnType<typeof setTimeout> | undefined
    let delay = RETRY_MIN_MS

    const changed = (next: SocialEvents) => {
      const before = queryClient.getQueryData<{ messages: number; requests: number }>(['social', 'unread'])
      queryClient.setQueryData(['social', 'unread'], { messages: next.messages, requests: next.requests })
      void queryClient.invalidateQueries({ queryKey: ['social', 'people'] })
      if (before?.messages !== next.messages || before?.requests !== next.requests) void queryClient.invalidateQueries({ queryKey: ['notifications'] })
      listeners.forEach((listener) => listener())
    }

    const loop = async () => {
      const mine = new AbortController()
      controller = mine
      while (!mine.signal.aborted) {
        try {
          const suffix = version === null ? '' : `?since=${version}`
          const next = await api.get<SocialEvents>(`/social/events${suffix}`, mine.signal)
          if (version === null) queryClient.setQueryData(['social', 'unread'], { messages: next.messages, requests: next.requests })
          else if (next.version !== version) changed(next)
          version = next.version
          delay = RETRY_MIN_MS
        } catch {
          if (mine.signal.aborted) return
          // The API restarting or the network dropping: wait a little longer each time, then ask again.
          await new Promise<void>((resolve) => {
            retry = setTimeout(resolve, delay)
          })
          delay = Math.min(delay * 2, RETRY_MAX_MS)
        }
      }
    }

    const stop = () => {
      controller?.abort()
      controller = null
      clearTimeout(retry)
    }

    const onVisibility = () => {
      if (document.visibilityState === 'visible') {
        if (!controller) void loop()
      } else stop()
    }

    if (document.visibilityState === 'visible') void loop()
    document.addEventListener('visibilitychange', onVisibility)
    return () => {
      document.removeEventListener('visibilitychange', onVisibility)
      stop()
    }
  }, [queryClient])
}
