import type { ReactNode } from 'react'
import { Link } from 'react-router'
import { Logo, Wordmark } from '../../ui/Logo'
import { SiteFooter } from '../../ui/SiteFooter'
import styles from './auth.module.css'

interface AuthLayoutProps {
  title: string
  subtitle?: ReactNode
  children: ReactNode
}

/** A poster of the brand on the left and one step's form on the right; on phones the form comes first. */
export function AuthLayout({ title, subtitle, children }: AuthLayoutProps) {
  return (
    <div className={styles.page}>
      <div className={styles.split}>
        <aside className={styles.poster} aria-hidden="true">
          <Link to="/" className={styles.posterBrand} tabIndex={-1}>
            <Wordmark size={28} />
          </Link>
          <div className={styles.posterMark}>
            <Logo size={520} label="" />
          </div>
          <svg className={styles.posterTrail} viewBox="0 0 600 200" preserveAspectRatio="none">
            <path d="M-10 170c80 0 90-90 170-90s90 70 170 60 90-110 280-120" />
          </svg>
          <p className={styles.posterLine}>
            Faro pra
            <br />
            vaga certa.
          </p>
        </aside>

        <main className={styles.main}>
          <div className={styles.column}>
            <Link to="/" className={styles.mobileBrand}>
              <Wordmark size={30} />
            </Link>
            <div className={styles.head}>
              <h1 className={styles.title}>{title}</h1>
              {subtitle && <p className={styles.subtitle}>{subtitle}</p>}
            </div>
            {children}
          </div>
        </main>
      </div>
      <SiteFooter />
    </div>
  )
}
