import { useId } from 'react'

const HEAD =
  'M6 29V15.5C6 9.7 10.2 5.5 16 5.5c3.4 0 5.6 1.4 7 3.6l1.6 2.6h3.2c1.6 0 2.7 1.3 2.7 2.8v1.4c0 1.4-1.2 2.6-2.6 2.6H21.5c-1 0-1.6.6-1.6 1.6V29Z'
const EAR = 'M10.5 9.2c2.6-.6 5 .9 5.3 3.6l.9 8c.3 2.6-1.5 4.7-3.8 4.7-2 0-3.5-1.5-3.6-3.4l-.6-9c-.1-1.9.9-3.5 1.8-3.9Z'

/**
 * The mark: a hound's head in profile, its blaze ear hanging, the eye cut through so any ground
 * shows. The silhouette also reads as a lowercase r. An empty label hides it from screen readers.
 */
export function Logo({ size = 24, label = 'rolehound' }: { size?: number; label?: string }) {
  const id = useId()
  const a11y = label ? { role: 'img', 'aria-label': label } : { 'aria-hidden': true }
  return (
    <svg width={size} height={size} viewBox="0 0 32 32" {...a11y}>
      <mask id={id}>
        <rect width="32" height="32" fill="#fff" />
        <circle cx="21.2" cy="11.6" r="1.35" fill="#000" />
      </mask>
      <path d={HEAD} fill="var(--ink)" mask={`url(#${id})`} />
      <rect x="27.5" y="11" width="3" height="3" rx="1.3" fill="var(--ink)" />
      <path d={EAR} fill="var(--signal)" />
    </svg>
  )
}

/** The mark beside the name, set in the display cut. */
export function Wordmark({ size = 22, className }: { size?: number; className?: string }) {
  return (
    <span
      className={className}
      style={{
        display: 'inline-flex',
        alignItems: 'center',
        gap: size * 0.32,
        fontFamily: 'var(--font-display)',
        fontStretch: '115%',
        fontWeight: 800,
        fontSize: size * 0.82,
        lineHeight: 1,
        letterSpacing: '-0.04em',
        color: 'var(--ink)',
      }}
    >
      <Logo size={size} label="" />
      rolehound
    </span>
  )
}
