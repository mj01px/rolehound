import { lazy, Suspense, useEffect, useRef, useState } from 'react'
import { Link } from 'react-router'
import { errorMessage } from '../../lib/api'
import { Alert } from '../../ui/Alert'
import { icons } from '../../app/navIcons'
import { Chat } from '../social/Chat'
import { displayName, lastLine, shortTime, usePeople, useSocialUnread, type PersonSummary } from '../social/api'
import { useSocialEvents } from '../social/events'
import { UnreadTitle } from './UnreadTitle'
import { HoundAvatar } from './HoundAvatar'
import { Ticks } from './Ticks'
import { useDock } from './dock'
import styles from './messages.module.css'

// The Hound's chat, with its FAQ and prompts, downloads only when someone opens it.
const AssistantChat = lazy(() => import('../assistant/AssistantChat').then((m) => ({ default: m.AssistantChat })))

const fold = (text: string) => text.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase()

const initial = (person: PersonSummary) => displayName(person).replace('@', '')[0]?.toUpperCase()

/**
 * The Mensagens bar in the corner: the assistant first, then friends, and each conversation
 * opens inside it. Collapsed, it shows the unread count.
 */
export function MessagesDock() {
  useSocialEvents()
  const unread = useSocialUnread().data?.messages ?? 0
  return (
    <>
      <UnreadTitle unread={unread} />
      <Dock unread={unread} />
    </>
  )
}

function Dock({ unread }: { unread: number }) {
  const dock = useDock()
  const people = usePeople()
  // Newest conversation first, then friends you never talked to, by name.
  const friends = (people.data ?? [])
    .filter((p) => p.relation === 'friends')
    .sort((a, b) => (b.last?.createdAt ?? '').localeCompare(a.last?.createdAt ?? '') || displayName(a).localeCompare(displayName(b), 'pt-BR'))
  const friend = dock.target && dock.target !== 'assistant' ? friends.find((f) => f.username === dock.target) : undefined

  // A click or tap anywhere outside the open panel folds it back into the bar.
  const panel = useRef<HTMLElement>(null)
  const { open, collapse } = dock
  useEffect(() => {
    if (!open) return
    const outside = (event: PointerEvent) => {
      if (panel.current && !panel.current.contains(event.target as Node)) collapse()
    }
    document.addEventListener('pointerdown', outside)
    return () => document.removeEventListener('pointerdown', outside)
  }, [open, collapse])

  if (!dock.open) {
    return (
      <button type="button" className={styles.bar} onClick={() => dock.show()} aria-label={unread > 0 ? `Mensagens, ${unread} não lidas` : 'Mensagens'}>
        <span className={styles.barIcon} aria-hidden="true">
          {icons.chat}
          {unread > 0 && <span className={styles.barCount}>{unread > 99 ? '99+' : unread}</span>}
        </span>
        <span className={styles.barLabel}>Mensagens</span>
        <span className={styles.barChevron} aria-hidden="true">
          {icons.chevronUp}
        </span>
      </button>
    )
  }

  const title = dock.target === 'assistant' ? 'Hound' : friend ? displayName(friend) : dock.target ? `@${dock.target}` : 'Mensagens'

  return (
    <section ref={panel} className={styles.panel} aria-label="Mensagens">
      <header className={styles.panelHead}>
        {dock.target ? (
          <button type="button" className={styles.headButton} onClick={dock.back} aria-label="Voltar para a lista">
            {icons.chevronLeft}
          </button>
        ) : null}
        {dock.target && dock.target !== 'assistant' ? (
          <Link to={`/amigos/${dock.target}`} className={styles.panelTitleLink} title="Ver perfil">
            {title}
          </Link>
        ) : (
          <>
            {dock.target === 'assistant' && <HoundAvatar size={28} />}
            <h2 className={styles.panelTitle}>{title}</h2>
          </>
        )}
        <button type="button" className={styles.headButton} onClick={dock.collapse} aria-label="Minimizar">
          {icons.chevronDown}
        </button>
      </header>
      {dock.target === 'assistant' ? (
        <Suspense fallback={<p className={styles.listNote}>Abrindo o Hound...</p>}>
          <AssistantChat />
        </Suspense>
      ) : dock.target ? (
        <Chat key={dock.target} username={dock.target} />
      ) : (
        <ConversationList friends={friends} loading={!people.data} error={people.isError ? people.error : null} />
      )}
    </section>
  )
}

function ConversationList({ friends, loading, error }: { friends: PersonSummary[]; loading: boolean; error: unknown }) {
  const dock = useDock()
  const [query, setQuery] = useState('')
  const words = fold(query.trim())
  const shown = words ? friends.filter((f) => fold([f.name, f.username, f.headline].filter(Boolean).join(' ')).includes(words)) : friends
  const assistantShown = !words || fold('hound assistente rolehound').includes(words)

  return (
    <div className={styles.listArea}>
      <div className={styles.search}>
        <span className={styles.searchIcon} aria-hidden="true">
          {icons.search}
        </span>
        <input
          type="search"
          className={styles.searchInput}
          value={query}
          onChange={(event) => setQuery(event.target.value)}
          placeholder="Buscar conversa"
          aria-label="Buscar conversa"
          maxLength={100}
        />
      </div>
      <ul className={styles.list}>
        {assistantShown && (
          <li>
            <button type="button" className={styles.row} onClick={() => dock.show('assistant')}>
              <HoundAvatar />
              <span className={styles.rowText}>
                <span className={styles.rowName}>Hound</span>
                <span className={styles.rowSub}>Seu farejador de vagas: entrevista, candidatura e dúvidas</span>
              </span>
            </button>
          </li>
        )}
        {error !== null && (
          <li className={styles.listNote}>
            <Alert>{errorMessage(error)}</Alert>
          </li>
        )}
        {shown.map((f) => (
          <li key={f.username}>
            <button type="button" className={styles.row} onClick={() => dock.show(f.username)}>
              <span className={styles.avatar} aria-hidden="true">
                {initial(f)}
              </span>
              <span className={styles.rowText}>
                <span className={styles.rowTop}>
                  <span className={f.unread > 0 ? `${styles.rowName} ${styles.rowNameUnread}` : styles.rowName}>{displayName(f)}</span>
                  {f.last && <span className={styles.rowTime}>{shortTime(f.last.createdAt)}</span>}
                </span>
                <span className={styles.rowBottom}>
                  <span className={f.unread > 0 ? `${styles.rowSub} ${styles.rowSubUnread}` : styles.rowSub}>{f.last ? lastLine(f.last) : (f.headline ?? 'Diga oi')}</span>
                  {f.unread > 0 ? (
                    <span className={styles.rowCount} aria-label={`${f.unread} não lidas`}>
                      {f.unread}
                    </span>
                  ) : (
                    f.last?.mine && <Ticks state={f.last.read ? 'read' : 'sent'} />
                  )}
                </span>
              </span>
            </button>
          </li>
        ))}
        {!loading && error === null && friends.length === 0 && <li className={styles.listNote}>Seus amigos aparecem aqui. Peça amizade em Amigos.</li>}
        {words && shown.length === 0 && !assistantShown && <li className={styles.listNote}>Nenhuma conversa com esse nome.</li>}
      </ul>
    </div>
  )
}
