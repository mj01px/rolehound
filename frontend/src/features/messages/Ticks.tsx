import styles from './messages.module.css'

export type Receipt = 'pending' | 'sent' | 'read'

const LABEL: Record<Receipt, string> = { pending: 'Não entregue', sent: 'Entregue', read: 'Visto' }

/**
 * WhatsApp style receipt for a message you sent: one check while it has not reached the
 * server (sending, or it failed), two once it did, two in the signal color once the friend
 * has opened the conversation.
 */
export function Ticks({ state }: { state: Receipt }) {
  return (
    <span className={state === 'read' ? `${styles.ticks} ${styles.ticksRead}` : styles.ticks} role="img" aria-label={LABEL[state]} title={LABEL[state]}>
      <svg width="16" height="11" viewBox="0 0 16 11" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
        {state === 'pending' ? (
          <path d="m3 6 3 3 6.5-7.5" />
        ) : (
          <>
            <path d="m1 6 3 3 6.5-7.5" />
            <path d="m7 8.5.5.5L14 1.5" />
          </>
        )}
      </svg>
    </span>
  )
}
