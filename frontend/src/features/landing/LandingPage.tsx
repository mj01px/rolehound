import { useState } from 'react'
import { Link } from 'react-router'
import { Logo, Wordmark } from '../../ui/Logo'
import { SiteFooter } from '../../ui/SiteFooter'
import styles from './landing.module.css'

type ProfileId = 'dev' | 'chem' | 'data'

const profiles: { id: ProfileId; label: string }[] = [
  { id: 'dev', label: 'Dev backend' },
  { id: 'chem', label: 'Química' },
  { id: 'data', label: 'Dados' },
]

interface SampleJob {
  title: string
  meta: string
  score: Record<ProfileId, number>
  why: Record<ProfileId, string>
}

// Made-up jobs: the demo only shows how one list ranks differently per profile.
const sampleJobs: SampleJob[] = [
  {
    title: 'Desenvolvedor(a) Backend Python Pleno',
    meta: 'Gupy · Remoto',
    score: { dev: 87, chem: 3, data: 44 },
    why: { dev: 'python, django, postgres no título', chem: 'fora da sua área', data: 'python e sql contam' },
  },
  {
    title: 'Analista de Controle de Qualidade',
    meta: 'Greenhouse · Presencial, Campinas',
    score: { dev: 4, chem: 91, data: 10 },
    why: { dev: 'fora da sua área', chem: 'HPLC, ISO 17025, BPL', data: 'pouco de dados' },
  },
  {
    title: 'Engenheiro(a) de Dados Júnior',
    meta: 'InHire · Híbrido, São Paulo',
    score: { dev: 52, chem: 12, data: 89 },
    why: { dev: 'python e sql, stack próxima', chem: 'fora da sua área', data: 'spark, airflow, sql no título' },
  },
  {
    title: 'Analista Financeiro com SQL',
    meta: 'Lever · Remoto',
    score: { dev: 9, chem: 6, data: 31 },
    why: { dev: 'finanças, não é vaga de tech', chem: 'fora da sua área', data: 'sql, mas a área é finanças' },
  },
  {
    title: 'Estágio em Desenvolvimento Java',
    meta: 'GitHub · Remoto',
    score: { dev: 38, chem: 2, data: 18 },
    why: { dev: 'java é stack vizinha', chem: 'fora da sua área', data: 'pouco de dados' },
  },
]

const HIGH = 60

const sources = ['Gupy', 'InHire', 'Greenhouse', 'Lever', 'GitHub', 'Workday', 'Alertas do LinkedIn', 'Alertas da Indeed', 'Sites de carreira']

const steps = [
  { title: 'Convite', text: 'Você recebe um e-mail com um link que vale uma vez, cria sua senha e liga a verificação em duas etapas se quiser.' },
  { title: 'Dossiê', text: 'Um JSON com sua experiência, feito numa IA de fora com o prompt que o rolehound te dá. Cola ou envia o arquivo.' },
  { title: 'Perfil de nota', text: 'A IA sugere termos e pesos a partir do dossiê. Você escolhe as opções e revisa antes de salvar.' },
  { title: 'Vagas e funil', text: 'As vagas chegam com nota. As boas viram destaque, e as candidaturas andam num funil até a proposta.' },
]

const features = [
  { title: 'Nota pelo seu perfil', text: 'Cada pessoa tem os próprios termos e pesos. A mesma vaga vale 87 pra um e 4 pra outro.' },
  { title: 'Funil de candidaturas', text: 'Da vaga que interessa até a proposta, com interações, lembretes e as atrasadas no topo.' },
  { title: 'Currículo sob medida', text: 'Gerado do seu dossiê pra cada vaga. O que mudou aparece numa comparação antes de baixar.' },
  { title: 'Pitch e análise ATS', text: 'O texto do "fale sobre você" pra cada vaga e uma leitura do seu currículo contra a descrição.' },
  { title: 'Avisos no Telegram', text: 'Destaque novo ou retorno atrasado chegam no celular, com botões pra agir ali mesmo.' },
  { title: 'Com os amigos', text: 'Mande uma vaga pra um amigo, converse no app e veja quem está procurando o quê.' },
]

const guarantees = ['Verificação em duas etapas', 'Chaves de IA guardadas criptografadas', 'Exporte ou apague tudo quando quiser', 'Dados tratados conforme a LGPD']

/** The public home for people without a session: what the app does, a live ranking demo and the way in. */
export function LandingPage() {
  return (
    <div className={styles.page}>
      <div className={styles.hero}>
        <svg className={styles.heroTrail} viewBox="0 0 1200 400" preserveAspectRatio="none" aria-hidden="true">
          <path d="M-20 330c160 0 200-180 360-180s180 150 340 120 200-230 540-250" />
        </svg>
        <nav className={styles.nav} aria-label="Principal">
          <a href="#topo" className={styles.navBrand} aria-label="rolehound, início">
            <Wordmark size={32} />
          </a>
          <div className={styles.navLinks}>
            <a href="#como">Como funciona</a>
            <a href="#recursos">Recursos</a>
            <a href="#dados">Seus dados</a>
            <Link to="/ajuda">Ajuda</Link>
          </div>
          <Link to="/login" className={`${styles.cta} ${styles.ctaHot}`}>
            Entrar
          </Link>
        </nav>

        <header id="topo" className={styles.heroBody}>
          <span className={styles.chip}>
            <span className={styles.chipDot} aria-hidden="true" />
            Acesso só por convite
          </span>
          <h1 className={styles.heroTitle}>Faro pra vaga certa.</h1>
          <p className={styles.heroLead}>
            O rolehound junta as vagas do Brasil num lugar só, dá uma nota pra cada uma a partir do seu perfil e acompanha suas candidaturas até a proposta.
          </p>
          <div className={styles.ctas}>
            <Link to="/login" className={`${styles.cta} ${styles.ctaLight} ${styles.ctaLarge}`}>
              Entrar com meu convite
            </Link>
            <a href="#como" className={`${styles.cta} ${styles.ctaOutline} ${styles.ctaLarge}`}>
              Como funciona
            </a>
          </div>
        </header>
      </div>

      <main>
        <RankingDemo />

        <section className={styles.sources} aria-labelledby="fontes-t">
          <p id="fontes-t">Lê as fontes por você, quatro vezes por dia</p>
          <div className={styles.marquee}>
            <div className={styles.marqueeTrack}>
              {[...sources, ...sources].map((name, i) => (
                <span key={i} className={styles.source} aria-hidden={i >= sources.length ? true : undefined}>
                  {name}
                  <span className={styles.sourceDot} aria-hidden="true">
                    ●
                  </span>
                </span>
              ))}
            </div>
          </div>
        </section>

        <section id="como" className={styles.section} aria-labelledby="como-t">
          <div className={styles.split}>
            <h2 id="como-t" className={styles.sectionTitle}>
              Do convite à primeira vaga boa em quatro passos.
            </h2>
            <p className={styles.sectionLead}>Você só faz o começo uma vez. Depois o rolehound coleta, dá nota e avisa, e você decide onde vale gastar energia.</p>
          </div>
          <ol className={styles.steps}>
            {steps.map((step, i) => (
              <li key={step.title} className={styles.step}>
                <span className={i === steps.length - 1 ? `${styles.stepNumber} ${styles.stepNumberHot}` : styles.stepNumber}>{i + 1}</span>
                <h3>{step.title}</h3>
                <p>{step.text}</p>
              </li>
            ))}
          </ol>
        </section>

        <section id="recursos" className={styles.features} aria-labelledby="recursos-t">
          <div className={styles.featuresInner}>
            <h2 id="recursos-t" className={styles.sectionTitle}>
              Feito pra quem está procurando de verdade.
            </h2>
            <div className={styles.featureGrid}>
              {features.map((feature, i) => (
                <article key={feature.title} className={i === 0 ? `${styles.feature} ${styles.featureDark}` : styles.feature}>
                  <h3>{feature.title}</h3>
                  <p>{feature.text}</p>
                </article>
              ))}
            </div>
          </div>
        </section>

        <section id="dados" className={styles.section} aria-labelledby="dados-t">
          <div className={`${styles.split} ${styles.splitCenter}`}>
            <div className={styles.stack}>
              <h2 id="dados-t" className={styles.sectionTitle}>
                Seus dados são seus.
              </h2>
              <p className={styles.sectionLead}>
                A IA usa a sua própria chave do OpenRouter e recebe só a parte do dossiê que cada função precisa. O currículo sob medida nunca inventa empresa, cargo, data ou habilidade: o código confere tudo contra o seu dossiê.
              </p>
            </div>
            <ul className={styles.guarantees}>
              {guarantees.map((text) => (
                <li key={text}>
                  <span className={styles.check} aria-hidden="true">
                    <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round">
                      <path d="M5 12.5l4.5 4.5L19 7.5" />
                    </svg>
                  </span>
                  {text}
                </li>
              ))}
            </ul>
          </div>
        </section>

        <section className={styles.invite} aria-labelledby="convite-t">
          <div className={styles.inviteCard}>
            <div className={styles.inviteMark} aria-hidden="true">
              <Logo size={360} label="" />
            </div>
            <div className={styles.inviteText}>
              <h2 id="convite-t" className={styles.inviteTitle}>
                Recebeu um convite?
              </h2>
              <p>Abra o link do e-mail pra criar sua senha. Já tem conta? É só entrar. Ficou com dúvida, as perguntas frequentes estão abertas pra todo mundo.</p>
            </div>
            <div className={styles.ctas}>
              <Link to="/login" className={`${styles.cta} ${styles.ctaHot} ${styles.ctaLarge}`}>
                Entrar
              </Link>
              <Link to="/ajuda" className={`${styles.cta} ${styles.ctaOutline} ${styles.ctaLarge}`}>
                Perguntas frequentes
              </Link>
            </div>
          </div>
        </section>
      </main>

      <SiteFooter />
    </div>
  )
}

/** The same five jobs, scored for the profile picked: the list reorders and the bars move. */
function RankingDemo() {
  const [profile, setProfile] = useState<ProfileId>('dev')
  const jobs = sampleJobs
    .map((job) => ({ title: job.title, meta: job.meta, score: job.score[profile], why: job.why[profile] }))
    .sort((a, b) => b.score - a.score)

  return (
    <section className={styles.demo} aria-labelledby="demo-t">
      <div className={styles.demoCard}>
        <div className={styles.demoHead}>
          <div className={styles.stackTight}>
            <h2 id="demo-t" className={styles.demoTitle}>
              Mesmas vagas, perfis diferentes
            </h2>
            <span className={styles.demoHint}>Troque o perfil e veja a nota de cada vaga mudar. Vagas de exemplo.</span>
          </div>
          <div className={styles.segments} role="group" aria-label="Perfil">
            {profiles.map((p) => (
              <button key={p.id} type="button" aria-pressed={p.id === profile} className={p.id === profile ? `${styles.segment} ${styles.segmentOn}` : styles.segment} onClick={() => setProfile(p.id)}>
                {p.label}
              </button>
            ))}
          </div>
        </div>
        <ul className={styles.demoList} aria-live="polite">
          {jobs.map((job) => {
            const high = job.score >= HIGH
            return (
              <li key={job.title} className={high ? `${styles.demoRow} ${styles.demoRowHigh}` : styles.demoRow}>
                <span className={high ? `${styles.badge} ${styles.badgeHigh}` : styles.badge}>{job.score}</span>
                <span className={styles.demoMain}>
                  <span className={styles.demoJob}>{job.title}</span>
                  <span className={styles.demoMeta}>{job.meta}</span>
                </span>
                <span className={styles.demoWhy}>
                  <span className={styles.bar}>
                    <span className={high ? `${styles.barFill} ${styles.barFillHigh}` : styles.barFill} style={{ width: `${job.score}%` }} />
                  </span>
                  <span>{job.why}</span>
                </span>
              </li>
            )
          })}
        </ul>
      </div>
    </section>
  )
}
