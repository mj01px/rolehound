import { Logo } from '../../ui/Logo'
import styles from './messages.module.css'

/** The assistant's face: the hound from the mark, sitting in a blaze wash. */
export function HoundAvatar({ size = 40 }: { size?: number }) {
  return (
    <span
      className={styles.hound}
      style={{ display: 'grid', placeItems: 'center', width: size, height: size, borderRadius: '50%', background: 'var(--signal-wash)' }}
      aria-hidden="true"
    >
      <Logo size={Math.round(size * 0.66)} label="" />
    </span>
  )
}
