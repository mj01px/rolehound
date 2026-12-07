import { useEffect, useMemo, useRef, useState } from 'react'
import { Link } from 'react-router'
import { Logo } from '../../ui/Logo'
import { useMe } from '../auth/api'
import { CONTACT_EMAIL, TOPICS, YEAR } from './faq'
import { fold, textOf } from './faqText'
import { TopicIcon } from './TopicIcon'
import styles from './help.module.css'

const plural = (count: number) => (count === 1 ? '1 pergunta' : `${count} perguntas`)

/**
 * The help center: public, outside the app's layout, so people who cannot sign in reach it too
 * (from the sign-in screens' footer). Topic cards, then every question by topic, searchable;
 * "/" focuses the search.
 */
export function HelpPage() {
  const signedIn = Boolean(useMe().data)
  const search = useRef<HTMLInputElement>(null)
  const [query, setQuery] = useState('')
  const searching = query.trim().length > 0

  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      const typing = event.target instanceof HTMLElement && ['INPUT', 'TEXTAREA'].includes(event.target.tagName)
      if (event.key === '/' && !typing) {
        event.preventDefault()
        search.current?.focus()
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [])

  const topics = useMemo(() => {
    const words = fold(query).split(/\s+/).filter(Boolean)
    if (words.length === 0) return TOPICS
    return TOPICS.map((topic) => ({
      ...topic,
      questions: topic.questions.filter((item) => {
        const haystack = fold(`${item.q} ${textOf(item.a)} ${item.keywords ?? ''}`)
        return words.every((word) => haystack.includes(word))
      }),
    })).filter((topic) => topic.questions.length > 0)
  }, [query])

  return (
    <div className={styles.page}>
      <header className={styles.bar}>
        <div className={styles.barInner}>
          <Link to={signedIn ? '/' : '/entrar'} className={styles.brand}>
            <Logo size={22} label="" />
            <span>rolehound</span>
            <span className={styles.crumb}>Ajuda</span>
          </Link>
          <Link to={signedIn ? '/' : '/entrar'} className={styles.back}>
            <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
              <path d="M15 6l-6 6 6 6" />
            </svg>
            {signedIn ? 'Voltar para o app' : 'Entrar'}
          </Link>
        </div>
      </header>

      <main className={styles.main}>
        <section className={styles.hero}>
          <h1 className={styles.title}>Como podemos ajudar?</h1>
          <p className={styles.lead}>Respostas rápidas sobre vagas, nota, IA, Dossier e a sua conta.</p>
          <label className={styles.search}>
            <span className={styles.srOnly}>Procurar nas perguntas</span>
            <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" aria-hidden="true">
              <circle cx="11" cy="11" r="7" />
              <path d="M20 20l-3.5-3.5" />
            </svg>
            <input ref={search} type="search" value={query} onChange={(event) => setQuery(event.target.value)} placeholder="Procure por senha, Telegram, nota..." />
            <kbd className={styles.kbd} aria-hidden="true">
              /
            </kbd>
          </label>
        </section>

        {!searching && (
          <nav aria-label="Temas" className={styles.cards}>
            {TOPICS.map((topic) => (
              <a key={topic.id} href={`#${topic.id}`} className={styles.card}>
                <span className={styles.cardIcon}>{topic.icon}</span>
                <span className={styles.cardText}>
                  <span className={styles.cardTitle}>{topic.title}</span>
                  <span className={styles.cardSummary}>{topic.summary}</span>
                </span>
                <span className={styles.cardCount}>{plural(topic.questions.length)}</span>
              </a>
            ))}
            <a href={`mailto:${CONTACT_EMAIL}`} className={`${styles.card} ${styles.cardContact}`}>
              <span className={styles.cardIcon}>
                <TopicIcon>
                  <rect x="3" y="5" width="18" height="14" rx="2" />
                  <path d="M3 7l9 6 9-6" />
                </TopicIcon>
              </span>
              <span className={styles.cardText}>
                <span className={styles.cardTitle}>Falar com a gente</span>
                <span className={styles.cardSummary}>{CONTACT_EMAIL}</span>
              </span>
            </a>
          </nav>
        )}

        <div className={styles.topics}>
          {topics.length === 0 ? (
            <p className={styles.empty}>
              Nada encontrado para "{query}". Tente outra palavra ou escreva para <a href={`mailto:${CONTACT_EMAIL}`}>{CONTACT_EMAIL}</a>.
            </p>
          ) : (
            topics.map((topic) => (
              <section key={topic.id} id={topic.id} className={styles.topic} aria-labelledby={`${topic.id}-title`}>
                <h2 id={`${topic.id}-title`} className={styles.topicTitle}>
                  {topic.title}
                </h2>
                <div className={styles.list}>
                  {topic.questions.map((item) => (
                    <details key={item.q} className={styles.item} open={searching || undefined}>
                      <summary className={styles.question}>
                        <span>{item.q}</span>
                        <svg
                          className={styles.chevron}
                          width="16"
                          height="16"
                          viewBox="0 0 24 24"
                          fill="none"
                          stroke="currentColor"
                          strokeWidth="1.5"
                          strokeLinecap="round"
                          aria-hidden="true"
                        >
                          <path d="M6 9l6 6 6-6" />
                        </svg>
                      </summary>
                      <div className={styles.answer}>{item.a}</div>
                    </details>
                  ))}
                </div>
              </section>
            ))
          )}

          <section className={styles.contact}>
            <div className={styles.contactText}>
              <h2 className={styles.contactTitle}>Não achou o que procurava?</h2>
              <p>Escreva para a gente. A resposta chega no seu e-mail.</p>
            </div>
            <a href={`mailto:${CONTACT_EMAIL}`} className={styles.contactButton}>
              Enviar e-mail
            </a>
          </section>
        </div>
      </main>

      <footer className={styles.footer}>
        <div className={styles.footerInner}>
          <span>© {YEAR} rolehound</span>
          <span className={styles.footerLinks}>
            <Link to="/termos">Termos de uso</Link>
            <Link to="/privacidade">Política de privacidade</Link>
          </span>
        </div>
      </footer>
    </div>
  )
}
