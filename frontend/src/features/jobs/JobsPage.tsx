import { useEffect, useState } from 'react'
import { Link, Outlet, useMatch, useSearchParams } from 'react-router'
import { errorMessage } from '../../lib/api'
import { Alert } from '../../ui/Alert'
import { Button } from '../../ui/Button'
import { Select } from '../../ui/Select'
import { icons } from '../../app/navIcons'
import { ShareJobDialog } from '../social/ShareJobDialog'
import { AddLinkDialog } from './AddLinkDialog'
import { useJobs, type JobCity, type JobFilters, type JobListItem, type JobView } from './api'
import { ago, archiveReasonLabel, seniorityLabels, sourceLabels, workModeLabels } from './labels'
import styles from './jobs.module.css'

const views: { value: JobView; label: string; count: 'all' | 'highlights' | 'archived' }[] = [
  { value: 'all', label: 'Todas', count: 'all' },
  { value: 'highlights', label: 'Destaques', count: 'highlights' },
  { value: 'archived', label: 'Arquivadas', count: 'archived' },
]

export function JobsPage() {
  const [params, setParams] = useSearchParams()
  const filters: JobFilters = {
    view: (params.get('aba') as JobView | null) ?? 'all',
    q: params.get('busca') ?? '',
    source: params.get('fonte') ?? '',
    workMode: params.get('modelo') ?? '',
    seniority: params.get('nivel') ?? '',
    city: params.get('cidade') ?? '',
  }
  const [search, setSearch] = useState(filters.q)
  const [adding, setAdding] = useState(false)
  const jobs = useJobs(filters)

  // Read the address bar, not this render's params: the router applies a change as a
  // transition, so a second quick change would otherwise start from the old address.
  const latest = () => new URLSearchParams(window.location.search)

  const setParam = (key: string, value: string) => {
    const next = latest()
    if (value) next.set(key, value)
    else next.delete(key)
    setParams(next, { replace: true })
  }

  const clearFilters = () => {
    const next = latest()
    for (const key of ['busca', 'fonte', 'modelo', 'nivel', 'cidade']) next.delete(key)
    setSearch('')
    setParams(next, { replace: true })
  }

  // Search waits for a pause in typing.
  useEffect(() => {
    if (search === filters.q) return
    const timer = setTimeout(() => setParam('busca', search.trim()), 300)
    return () => clearTimeout(timer)
  })

  const pages = jobs.data?.pages ?? []
  const counts = pages[0]?.counts
  const items = pages.flatMap((page) => page.items)
  const filtered = Boolean(filters.q || filters.source || filters.workMode || filters.seniority || filters.city)
  const openId = useMatch('/vagas/:id')?.params.id
  const query = params.toString()

  return (
    <div className={styles.page}>
      <header className={styles.header}>
        <div>
          <h1 className={styles.title}>Vagas</h1>
          {counts && counts.new > 0 && <p className={styles.muted}>{counts.new === 1 ? '1 vaga nova' : `${counts.new} vagas novas`} desde a sua última visita</p>}
        </div>
        <Button onClick={() => setAdding(true)} title="Adicione uma vaga pelo link dela">
          <span className={styles.addIcon} aria-hidden="true">
            {icons.plus}
          </span>
          Adicionar vaga
        </Button>
      </header>

      <nav aria-label="Visões" className={styles.tabs}>
        {views.map((view) => (
          <button
            key={view.value}
            type="button"
            className={filters.view === view.value ? `${styles.tab} ${styles.tabActive}` : styles.tab}
            aria-current={filters.view === view.value ? 'page' : undefined}
            onClick={() => setParam('aba', view.value === 'all' ? '' : view.value)}
          >
            {view.label}
            {counts && <span className={styles.tabCount}>{counts[view.count]}</span>}
          </button>
        ))}
      </nav>

      <div className={styles.toolbar}>
        <div className={styles.searchBox}>
          <span className={styles.searchIcon} aria-hidden="true">
            {icons.search}
          </span>
          <input
            type="search"
            className={styles.searchInput}
            placeholder="Buscar por cargo ou empresa"
            aria-label="Buscar por cargo ou empresa"
            value={search}
            onChange={(event) => setSearch(event.target.value)}
            maxLength={100}
          />
          {search && (
            <button type="button" className={styles.searchClear} onClick={() => setSearch('')} aria-label="Apagar a busca">
              {icons.close}
            </button>
          )}
        </div>
        <div className={styles.pills}>
          <Pill label="Fonte" value={filters.source} options={sourceLabels} onChange={(value) => setParam('fonte', value)} />
          <Pill label="Modelo" value={filters.workMode} options={workModeLabels} onChange={(value) => setParam('modelo', value)} />
          <Pill label="Nível" value={filters.seniority} options={seniorityLabels} onChange={(value) => setParam('nivel', value)} />
          <CityPill value={filters.city} cities={pages[0]?.cities ?? []} onChange={(value) => setParam('cidade', value)} />
          {filtered && (
            <button type="button" className={styles.clearAll} onClick={clearFilters}>
              Limpar
            </button>
          )}
        </div>
      </div>

      {jobs.isError && <Alert>{errorMessage(jobs.error)}</Alert>}

      {jobs.data && items.length === 0 && (
        <p className={styles.empty}>
          {filtered
            ? 'Nenhuma vaga com esses filtros.'
            : filters.view === 'archived'
              ? 'Nada arquivado ainda.'
              : 'Nenhuma vaga combina com o seu perfil por enquanto. A coleta roda quatro vezes por dia.'}
        </p>
      )}

      <ul className={styles.list} aria-busy={jobs.isFetching}>
        {items.map((job) => (
          <JobRow key={job.id} job={job} open={job.id === openId} panelOpen={openId !== undefined} search={query} />
        ))}
      </ul>

      {jobs.hasNextPage && (
        <Button variant="ghost" onClick={() => void jobs.fetchNextPage()} disabled={jobs.isFetchingNextPage}>
          {jobs.isFetchingNextPage ? 'Carregando...' : `Mostrar mais (${(pages[0]?.total ?? 0) - items.length} restantes)`}
        </Button>
      )}

      {adding && <AddLinkDialog onClose={() => setAdding(false)} />}
      <Outlet />
    </div>
  )
}

/** Opens the job in the side panel, keeping the filters; switching jobs replaces the entry so back still closes the panel. */
function JobRow({ job, open, panelOpen, search }: { job: JobListItem; open: boolean; panelOpen: boolean; search: string }) {
  const meta = [job.company, job.location].filter(Boolean).join(' · ')
  const facts = [
    job.market ? `Mercado CLT R$ ${job.market.median.toLocaleString('pt-BR')}` : null,
    job.workMode !== 'unknown' ? workModeLabels[job.workMode] : null,
    job.seniority !== 'unknown' ? seniorityLabels[job.seniority] : null,
    sourceLabels[job.source] ?? job.source,
  ].filter(Boolean)
  const warning = job.archiveReason ? archiveReasonLabel(job.archiveReason) : job.closedAtSource ? 'Encerrada na fonte' : null
  const [sharing, setSharing] = useState(false)

  return (
    <li className={styles.rowItem}>
      <Link
        to={{ pathname: `/vagas/${job.id}`, search }}
        replace={panelOpen}
        aria-current={open ? 'true' : undefined}
        className={open ? `${styles.row} ${styles.rowOpen}` : styles.row}
      >
        <span className={job.isHighlight ? `${styles.rowScore} ${styles.rowScoreHigh}` : styles.rowScore} title={job.isHighlight ? 'Score, destaque' : 'Score'}>
          {job.score}
        </span>
        <span className={styles.rowMain}>
          <span className={styles.rowTitle}>
            {job.isNew && <span className={styles.newDot} aria-label="Nova" />}
            {job.title}
          </span>
          {meta && <span className={styles.rowMeta}>{meta}</span>}
          <span className={styles.rowFacts}>
            {facts.join(' · ')}
            {warning && <span className={styles.rowWarn}> · {warning}</span>}
          </span>
        </span>
        <span className={styles.rowWhen}>{ago(job.publishedAt ?? job.firstSeenAt)}</span>
      </Link>
      <button type="button" className={styles.rowShare} onClick={() => setSharing(true)} aria-label={`Enviar a um amigo: ${job.title}`} title="Enviar a um amigo">
        <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
          <path d="M14.5 21.7a.5.5 0 0 0 .9-.1L22 2.6a.5.5 0 0 0-.6-.6L2.4 8.6a.5.5 0 0 0-.1.9l7.9 3.2a2 2 0 0 1 1.1 1.1z" />
          <path d="m21.9 2.1-10.9 10.9" />
        </svg>
      </button>
      {sharing && <ShareJobDialog jobId={job.id} title={job.title} onClose={() => setSharing(false)} />}
    </li>
  )
}

/** A filter as a small pill that shows the chosen value. */
function Pill({ label, value, options, onChange }: { label: string; value: string; options: Record<string, string>; onChange: (value: string) => void }) {
  const choices = [
    { value: '', label: `${label}: todos` },
    ...Object.entries(options)
      .filter(([key]) => key !== 'unknown')
      .map(([key, text]) => ({ value: key, label: text })),
  ]
  return <Select variant="pill" label={label} value={value} options={choices} empty="" display={value ? options[value] : label} onChange={onChange} />
}

/** Cities come from the jobs of the open view, so presencial jobs can be narrowed to where the person lives. */
function CityPill({ value, cities, onChange }: { value: string; cities: JobCity[]; onChange: (value: string) => void }) {
  if (cities.length === 0 && !value) return null
  const known = cities.some((city) => city.name === value)
  const choices = [
    { value: '', label: 'Cidade: todas' },
    ...(value && !known ? [{ value, label: value }] : []),
    ...cities.map((city) => ({ value: city.name, label: `${city.name} (${city.count})` })),
  ]
  return <Select variant="pill" label="Cidade" value={value} options={choices} empty="" display={value || 'Cidade'} onChange={onChange} />
}
