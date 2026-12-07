import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router'
import { errorMessage } from '../../lib/api'
import { Alert } from '../../ui/Alert'
import { Button } from '../../ui/Button'
import { Modal, ModalHead } from '../../ui/Modal'
import { useJob } from '../jobs/api'
import { useDock } from '../messages/dock'
import { displayName, sendMessage, usePeople, type PersonSummary } from './api'
import styles from './social.module.css'

/** Accents and case do not matter when looking for a friend: "joao" finds "João". */
const fold = (text: string) => text.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase()

/**
 * Sends a job to one or more friends, as a card in each conversation: a search on top, the
 * friends with a checkbox each, and the original posting's link at the bottom. The modal
 * keeps one size in every state.
 */
export function ShareJobDialog({ jobId, title, onClose }: { jobId: string; title: string; onClose: () => void }) {
  const queryClient = useQueryClient()
  const dock = useDock()
  const people = usePeople()
  const job = useJob(jobId)
  const friends = (people.data ?? []).filter((person) => person.relation === 'friends')
  const [query, setQuery] = useState('')
  const [picked, setPicked] = useState<string[]>([])
  const [sending, setSending] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [sentTo, setSentTo] = useState<PersonSummary[] | null>(null)
  const [copied, setCopied] = useState(false)

  const words = fold(query.trim())
  const shown = words ? friends.filter((f) => fold([f.name, f.username, f.headline].filter(Boolean).join(' ')).includes(words)) : friends
  const url = job.data?.url

  const toggle = (username: string) => setPicked((current) => (current.includes(username) ? current.filter((u) => u !== username) : [...current, username]))

  const send = async () => {
    setSending(true)
    setError(null)
    const results = await Promise.allSettled(picked.map((username) => sendMessage(username, { body: '', jobId })))
    const failed = picked.filter((_, index) => results[index]?.status === 'rejected')
    void queryClient.invalidateQueries({ queryKey: ['social'] })
    setSending(false)
    if (failed.length === 0) {
      setSentTo(friends.filter((f) => picked.includes(f.username)))
      return
    }

    // Keep only the ones that did not go, so a second click retries just those.
    const reason = results.find((r) => r.status === 'rejected')
    const names = friends.filter((f) => failed.includes(f.username)).map(displayName)
    setPicked(failed)
    setError(`Não foi para ${names.join(', ')}. ${reason?.status === 'rejected' ? errorMessage(reason.reason) : ''}`.trim())
  }

  const copy = async () => {
    if (!url) return
    await navigator.clipboard.writeText(url)
    setCopied(true)
    setTimeout(() => setCopied(false), 2000)
  }

  const only = sentTo?.length === 1 ? sentTo[0] : undefined

  return (
    <Modal titleId="share-title" onClose={onClose}>
      <div className={styles.share}>
        <div className={styles.shareHead}>
          <ModalHead id="share-title" title="Enviar vaga" text={title} onClose={onClose} />
        </div>

        {sentTo ? (
          <p className={`${styles.hint} ${styles.shareDone}`}>
            Enviada para {sentTo.map(displayName).join(', ')}. A vaga aparece na conversa e abre para a pessoa, mesmo fora do perfil dela.
          </p>
        ) : (
          <>
            <div className={styles.shareSearch}>
              <svg
                className={styles.shareSearchIcon}
                width="16"
                height="16"
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                strokeWidth="1.5"
                strokeLinecap="round"
                aria-hidden="true"
              >
                <circle cx="11" cy="11" r="7" />
                <path d="m20 20-3.5-3.5" />
              </svg>
              <input
                type="search"
                className={styles.shareSearchInput}
                value={query}
                onChange={(event) => setQuery(event.target.value)}
                placeholder="Buscar amigo"
                aria-label="Buscar amigo"
                maxLength={100}
              />
            </div>
            <ul className={styles.shareList} aria-label="Amigos">
              {people.isError && (
                <li className={styles.shareEmpty}>
                  <Alert>{errorMessage(people.error)}</Alert>
                </li>
              )}
              {people.data && friends.length === 0 && (
                <li className={styles.shareEmpty}>
                  Você ainda não tem amigos no Rolehound. Peça amizade em{' '}
                  <Link to="/amigos" onClick={onClose}>
                    Amigos
                  </Link>
                  .
                </li>
              )}
              {friends.length > 0 && shown.length === 0 && <li className={styles.shareEmpty}>Nenhum amigo com esse nome.</li>}
              {shown.map((friend) => {
                const on = picked.includes(friend.username)
                return (
                  <li key={friend.username}>
                    <label className={on ? `${styles.shareRow} ${styles.shareRowOn}` : styles.shareRow}>
                      <span className={styles.avatar} aria-hidden="true">
                        {displayName(friend).replace('@', '')[0]?.toUpperCase()}
                      </span>
                      <span className={styles.personText}>
                        <span className={styles.personName}>{displayName(friend)}</span>
                        {friend.headline && <span className={styles.shareHeadline}>{friend.headline}</span>}
                      </span>
                      <input type="checkbox" className={styles.shareCheck} checked={on} onChange={() => toggle(friend.username)} />
                    </label>
                  </li>
                )
              })}
            </ul>
          </>
        )}

        <div className={styles.shareFoot}>
          {error && <Alert>{error}</Alert>}
          <div className={styles.shareFootRow}>
            {url ? (
              <button type="button" className={styles.shareCopy} onClick={() => void copy()}>
                <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                  <path d="M10 13a5 5 0 0 0 7.5.5l3-3a5 5 0 0 0-7-7l-1.7 1.7" />
                  <path d="M14 11a5 5 0 0 0-7.5-.5l-3 3a5 5 0 0 0 7 7l1.7-1.7" />
                </svg>
                {copied ? 'Link copiado' : 'Copiar link da vaga'}
              </button>
            ) : (
              <span />
            )}
            {only ? (
              <Button
                onClick={() => {
                  onClose()
                  dock.show(only.username)
                }}
              >
                Abrir conversa
              </Button>
            ) : sentTo ? (
              <Button onClick={onClose}>Fechar</Button>
            ) : (
              <Button onClick={() => void send()} disabled={sending || picked.length === 0}>
                {sending ? 'Enviando...' : picked.length > 1 ? `Enviar para ${picked.length}` : 'Enviar'}
              </Button>
            )}
          </div>
        </div>
      </div>
    </Modal>
  )
}
