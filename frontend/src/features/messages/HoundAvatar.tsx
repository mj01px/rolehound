import styles from './messages.module.css'

/** The assistant's face: the logo's r grown into a hound, a hanging ear and the signal cursor for an eye. */
export function HoundAvatar({ size = 40 }: { size?: number }) {
  return (
    <svg className={styles.hound} width={size} height={size} viewBox="0 0 40 40" aria-hidden="true">
      <circle cx="20" cy="20" r="20" fill="var(--signal-wash)" />
      <path d="M13 30V18a5 5 0 0 1 5-5h6l6 5.5" fill="none" stroke="var(--ink)" strokeWidth="3.5" strokeLinejoin="round" />
      <path d="M17 13.5v9" fill="none" stroke="var(--muted)" strokeWidth="3" />
      <rect x="22.5" y="17" width="3.5" height="3.5" fill="var(--signal)" />
    </svg>
  )
}
