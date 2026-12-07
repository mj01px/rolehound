import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
import { Link } from 'react-router'
import { errorMessage } from '../../lib/api'
import { Alert } from '../../ui/Alert'
import { Button } from '../../ui/Button'
import { useDock } from '../messages/dock'
import { SendIcon } from '../messages/SendIcon'
import { Ticks } from '../messages/Ticks'
import { fetchMessages, markRead, sendMessage, type MessageItem } from './api'
import { onSocialChange } from './events'
import styles from '../messages/messages.module.css'

/** A conversation as the browser keeps it: messages in time order, oldest first. */
interface ChatState {
  items: MessageItem[]
  hasMore: boolean
  readUpTo: string | null
}

const chatKey = (username: string) => ['social', 'chat', username] as const

/**
 * The conversation. Kept in the query cache for half an hour, so opening it again shows the
 * messages at once and only asks for what arrived since. New messages and read receipts come
 * when /social/events says something changed (see events.ts), not on a timer.
 */
export function Chat({ username }: { username: string }) {
  const queryClient = useQueryClient()
  const dock = useDock()
  const key = chatKey(username)
  const [error, setError] = useState<unknown>(null)
  const [draft, setDraft] = useState('')
  const [sending, setSending] = useState(false)
  // Messages typed here that the server has not confirmed: on their way, or failed. `after`: the
  // newest message when it was typed, in the server's clock.
  const [outbox, setOutbox] = useState<{ key: number; body: string; failed: boolean; after: string | undefined }[]>([])
  const list = useRef<HTMLOListElement>(null)
  const stickToBottom = useRef(true)
  const busy = useRef(false)
  const again = useRef(false)

  // Marks what arrived as read without making the chat wait; the events answer updates the counts.
  const readAll = (incoming: MessageItem[]) => {
    if (incoming.some((m) => !m.mine && !m.readAt)) markRead(username).catch(setError)
  }

  const chat = useQuery({
    queryKey: key,
    queryFn: async ({ signal }): Promise<ChatState> => {
      const page = await fetchMessages(username, {}, signal)
      readAll(page.items)
      return { items: page.items, hasMore: page.hasMore, readUpTo: page.readUpTo }
    },
    staleTime: Infinity,
    gcTime: 30 * 60_000,
  })
  const messages = chat.data?.items ?? []
  const hasMore = chat.data?.hasMore ?? false
  const readUpTo = chat.data?.readUpTo ?? null

  const add = (incoming: MessageItem[], where: 'end' | 'start', extra: Partial<Omit<ChatState, 'items'>> = {}) =>
    queryClient.setQueryData<ChatState>(key, (current) => {
      const base = current ?? { items: [], hasMore: false, readUpTo: null }
      const known = new Set(base.items.map((m) => m.id))
      const fresh = incoming.filter((m) => !known.has(m.id))
      return { ...base, ...extra, items: where === 'end' ? [...base.items, ...fresh] : [...fresh, ...base.items] }
    })

  // Asks for what arrived after the newest message we hold, and the friend's read point.
  // Calls that land while one is running run once more after it, never in parallel.
  const catchUp = async () => {
    if (busy.current) {
      again.current = true
      return
    }

    busy.current = true
    try {
      do {
        again.current = false
        const current = queryClient.getQueryData<ChatState>(key)
        if (!current) break
        const page = await fetchMessages(username, { after: current.items.at(-1)?.createdAt })
        add(page.items, 'end', { readUpTo: page.readUpTo })
        readAll(page.items)
      } while (again.current)
      setError(null)
    } catch (err) {
      setError(err)
    } finally {
      busy.current = false
    }
  }

  // A conversation opened again from the cache asks only for what is new; then every change
  // the events loop reports brings the next messages or the green checks.
  useEffect(() => {
    if (queryClient.getQueryData(key)) void catchUp()
    return onSocialChange(() => void catchUp())
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [username])

  // New messages keep the view at the bottom, unless the person scrolled up to read.
  useEffect(() => {
    const element = list.current
    if (element && stickToBottom.current) element.scrollTop = element.scrollHeight
  }, [messages.length, outbox.length])

  const older = async () => {
    const first = messages[0]
    if (!first) return
    stickToBottom.current = false
    try {
      const page = await fetchMessages(username, { before: first.createdAt })
      add(page.items, 'start', { hasMore: page.hasMore })
    } catch (err) {
      setError(err)
    }
  }

  const deliver = async (key: number, body: string) => {
    setOutbox((current) => current.map((m) => (m.key === key ? { ...m, failed: false } : m)))
    try {
      const message = await sendMessage(username, { body })
      setOutbox((current) => current.filter((m) => m.key !== key))
      add([message], 'end')
      setError(null)
    } catch (err) {
      setOutbox((current) => current.map((m) => (m.key === key ? { ...m, failed: true } : m)))
      setError(err)
    }
  }

  const send = async () => {
    const body = draft.trim()
    if (!body || sending) return
    const key = Date.now()
    setSending(true)
    stickToBottom.current = true
    setOutbox((current) => [...current, { key, body, failed: false, after: messages.at(-1)?.createdAt }])
    setDraft('')
    await deliver(key, body)
    setSending(false)
  }

  const onKey = (event: KeyboardEvent<HTMLTextAreaElement>) => {
    if (event.key === 'Enter' && !event.shiftKey) {
      event.preventDefault()
      void send()
    }
  }

  return (
    <div className={styles.conversation}>
      <ol
        ref={list}
        className={styles.messages}
        aria-live="polite"
        onScroll={(event) => {
          const element = event.currentTarget
          stickToBottom.current = element.scrollHeight - element.scrollTop - element.clientHeight < 40
        }}
      >
        {hasMore && (
          <li className={styles.older}>
            <Button variant="ghost" onClick={() => void older()}>
              Mensagens anteriores
            </Button>
          </li>
        )}
        {chat.isSuccess && messages.length === 0 && <li className={styles.empty}>Nenhuma mensagem ainda. Diga oi, ou mande uma vaga pelo aviãozinho na lista de vagas.</li>}
        {messages.map((message) => (
          <li key={message.id} className={message.mine ? `${styles.message} ${styles.mine}` : styles.message}>
            {message.job && (
              <Link to={`/vagas/${message.job.id}`} className={styles.jobCard} onClick={dock.collapse}>
                <span className={styles.jobTitle}>{message.job.title}</span>
                <span className={styles.jobMeta}>{[message.job.company, message.job.location].filter(Boolean).join(' · ')}</span>
              </Link>
            )}
            {message.body && <span className={styles.messageText}>{message.body}</span>}
            <span className={styles.when}>
              {when(message.createdAt)}
              {message.mine && <Ticks state={message.readAt !== null || (readUpTo !== null && new Date(readUpTo) >= new Date(message.createdAt)) ? 'read' : 'sent'} />}
            </span>
          </li>
        ))}
        {outbox
          // The events answer can bring the sent message before the send itself returns: show it once.
          .filter((pending) => !messages.some((m) => m.mine && m.body === pending.body && (pending.after === undefined || m.createdAt > pending.after)))
          .map((pending) => (
            <li key={pending.key} className={`${styles.message} ${styles.mine}`}>
              <span className={styles.messageText}>{pending.body}</span>
              <span className={styles.when}>
                {pending.failed ? (
                  <button type="button" className={styles.retry} onClick={() => void deliver(pending.key, pending.body)}>
                    Não enviada. Tentar de novo
                  </button>
                ) : (
                  'Enviando'
                )}
                <Ticks state="pending" />
              </span>
            </li>
          ))}
      </ol>
      {chat.isError && <Alert>{errorMessage(chat.error)}</Alert>}
      {error !== null && <Alert>{errorMessage(error)}</Alert>}
      <div className={`${styles.compose} ${styles.composeRow}`}>
        <textarea
          className={styles.input}
          rows={2}
          maxLength={2000}
          value={draft}
          onChange={(event) => setDraft(event.target.value)}
          onKeyDown={onKey}
          placeholder="Escreva uma mensagem"
          aria-label="Mensagem"
        />
        <button type="button" className={styles.send} onClick={() => void send()} disabled={sending || draft.trim().length === 0} aria-label="Enviar">
          <SendIcon />
        </button>
      </div>
    </div>
  )
}

const when = (iso: string) => {
  const date = new Date(iso)
  const today = new Date().toDateString() === date.toDateString()
  return today
    ? date.toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' })
    : date.toLocaleString('pt-BR', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })
}
