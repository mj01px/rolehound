import { useState } from 'react'
import { statusInfo, useBoard, type ApplicationCard } from '../funnel/api'

/** What is open behind the panel: a job of the list, a funnel card, or nothing. */
export type Opened = { jobId: string } | { applicationId: string } | null

/**
 * The jobs a mode can work on: the one open behind the panel, then the funnel's,
 * interviews first. Starts on the open job, or the first of the list.
 */
export function useJobChoice(opened: Opened) {
  const board = useBoard()
  const applications = uniqueByJob([...(board.data?.columns.flatMap((column) => column.items) ?? []), ...(board.data?.closed ?? [])]).sort(
    (a, b) => Number(b.status === 'interview') - Number(a.status === 'interview'),
  )
  const openJobId = opened === null ? null : 'jobId' in opened ? opened.jobId : (applications.find((a) => a.id === opened.applicationId)?.jobId ?? null)
  const openOutsideFunnel = openJobId !== null && !applications.some((a) => a.jobId === openJobId)
  const [picked, setPicked] = useState('')

  const choices = [
    ...(openOutsideFunnel ? [{ value: openJobId, label: 'A vaga aberta agora' }] : []),
    ...applications.map((a) => ({ value: a.jobId, label: `${a.title}${a.company ? ` · ${a.company}` : ''} (${statusInfo(a.status).label})` })),
  ]
  const chosen = picked || openJobId || choices[0]?.value || ''
  return { board, choices, chosen, setChosen: setPicked, openJobId: openOutsideFunnel ? openJobId : null }
}

export type JobChoice = ReturnType<typeof useJobChoice>

function uniqueByJob(items: ApplicationCard[]) {
  const seen = new Set<string>()
  return items.filter((item) => (seen.has(item.jobId) ? false : (seen.add(item.jobId), true)))
}
