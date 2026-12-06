import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
import { Link } from 'react-router'
import { errorMessage } from '../../lib/api'
import { Alert } from '../../ui/Alert'
import { Button } from '../../ui/Button'
import { SendIcon } from '../assistant/AssistantChat'
import { Ticks } from '../messages/Ticks'
import { fetchMessages, markRead, sendMessage, type MessageItem } from './api'
import styles from '../messages/messages.module.css'

/** How often the open conversation asks for new messages. Only while it is open and the tab is visible. */
const POLL_MS = 4_000

/**
 * The conversation. Loads the latest page, then asks every few seconds for what arrived
 * since the newest message, only while the tab is visible. Older pages load on request.
 */
export function Chat({ username }: { username: string }) {
  const queryClient = useQueryClient()
  const [messages, setMessages] = useState<MessageItem[]>([])
  const [hasMore, setHasMore] = useState(false)
  const [readUpTo, setReadUpTo] = useState<string | null>(null)
  const [loaded, setLoaded] = useState(false)
  const [error, setError] = useState<unknown>(null)
  const [draft, setDraft] = useState('')
  const [sending, setSending] = useState(false)
  // Messages typed here that the server has not confirmed: on their way, or failed.
  const [outbox, setOutbox] = useState<{ key: number; body: string; failed: boolean }[]>([])
  const list = useRef<HTMLOListElement>(null)
  const newest = useRef<string | undefined>(undefined)
  const stickToBottom = useRef(true)

  const add = (incoming: MessageItem[], where: 'end' | 'start') => {
    if (incoming.length === 0) return
    setMessages((current) => {
      const known = new Set(current.map((m) => m.id))
      const fresh = incoming.filter((m) => !known.has(m.id))
      return where === 'end' ? [...current, ...fresh] : [...fresh, ...current]
    })
    if (where === 'end') newest.current = incoming[incoming.length - 1]?.createdAt ?? newest.current
  }

  const readAll = async (incoming: MessageItem[]) => {
    if (!incoming.some((m) => !m.mine && !m.readAt)) return
    await markRead(username)
    void queryClient.invalidateQueries({ queryKey: ['social', 'unread'] })
    void queryClient.invalidateQueries({ queryKey: ['social', 'people'] })
    void queryClient.invalidateQueries({ queryKey: ['notifications'] })
  }

  useEffect(() => {
    const controller = new AbortController()
    let timer: ReturnType<typeof setTimeout> | undefined

    const poll = async () => {
      if (document.visibilityState === 'visible') {
        try {
          const page = await fetchMessages(username, { after: newest.current }, controller.signal)
          add(page.items, 'end')
          setReadUpTo(page.readUpTo)
          await readAll(page.items)
          setError(null)
        } catch (err) {
          if (!controller.signal.aborted) setError(err)
        }
      }

      if (!controller.signal.aborted) timer = setTimeout(() => void poll(), POLL_MS)
    }

    void (async () => {
      try {
        const page = await fetchMessages(username, {}, controller.signal)
        add(page.items, 'end')
        setReadUpTo(page.readUpTo)
        setHasMore(page.hasMore)
        setLoaded(true)
        await readAll(page.items)
      } catch (err) {
        if (!controller.signal.aborted) setError(err)
      }

      if (!controller.signal.aborted) timer = setTimeout(() => void poll(), POLL_MS)
    })()

    return () => {
      controller.abort()
      clearTimeout(timer)
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [username])

  // New messages keep the view at the bottom, unless the person scrolled up to read.
  useEffect(() => {
    const element = list.current
    if (element && stickToBottom.current) element.scrollTop = element.scrollHeight
  }, [messages])

  const older = async () => {
    const first = messages[0]
    if (!first) return
    stickToBottom.current = false
    const page = await fetchMessages(username, { before: first.createdAt })
    add(page.items, 'start')
    setHasMore(page.hasMore)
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
    setOutbox((current) => [...current, { key, body, failed: false }])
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
        {loaded && messages.length === 0 && <li className={styles.empty}>Nenhuma mensagem ainda. Diga oi, ou mande uma vaga pelo aviãozinho na lista de vagas.</li>}
        {messages.map((message) => (
          <li key={message.id} className={message.mine ? `${styles.message} ${styles.mine}` : styles.message}>
            {message.job && (
              <Link to={`/vagas/${message.job.id}`} className={styles.jobCard}>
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
        {outbox.map((pending) => (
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
