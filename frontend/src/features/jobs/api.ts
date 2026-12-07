import { keepPreviousData, useInfiniteQuery, useMutation, useQuery, useQueryClient, type InfiniteData, type QueryClient } from '@tanstack/react-query'
import { api } from '../../lib/api'
import type { ArchiveReason } from './labels'

export type JobView = 'all' | 'highlights' | 'archived'

export interface JobListItem {
  id: string
  title: string
  company: string
  location: string
  source: string
  workMode: string
  seniority: string
  score: number
  isHighlight: boolean
  isNew: boolean
  tags: string[]
  publishedAt: string | null
  firstSeenAt: string
  closedAtSource: boolean
  archiveReason: string | null
  /** Pay of full-time CLT hires for the closest occupation (Novo CAGED); null when no occupation fits. */
  market: MarketSalary | null
}

export interface JobCounts {
  all: number
  highlights: number
  archived: number
  new: number
}

export interface JobListResponse {
  items: JobListItem[]
  total: number
  offset: number
  limit: number
  counts: JobCounts
  /** The cities of the jobs in the open view, most jobs first. */
  cities: JobCity[]
}

export interface JobCity {
  name: string
  count: number
}

export interface JobDetail {
  job: JobListItem
  description: string
  url: string
  matchedGroups: string[]
  addedByUser: boolean
  applicationId: string | null
  closedAt: string | null
  archivedAt: string | null
  archiveNote: string | null
  /** The company behind the job, when people can follow it. */
  company: { targetId: string; name: string; following: boolean } | null
}

export interface MarketSalary {
  occupation: string
  /** A state abbreviation, or "Brasil" when the job names no state or it has too few hires. */
  area: string
  hires: number
  low: number
  median: number
  high: number
  period: string
}

export interface JobFilters {
  view: JobView
  q: string
  source: string
  workMode: string
  seniority: string
  city: string
}

export const PAGE_SIZE = 50

const jobsKey = ['jobs'] as const

export function useJobs(filters: JobFilters) {
  return useInfiniteQuery({
    queryKey: [...jobsKey, 'list', filters],
    initialPageParam: 0,
    queryFn: ({ pageParam, signal }) => {
      const params = new URLSearchParams({ view: filters.view, limit: String(PAGE_SIZE), offset: String(pageParam) })
      for (const key of ['q', 'source', 'workMode', 'seniority', 'city'] as const) {
        if (filters[key]) params.set(key, filters[key])
      }
      return api.get<JobListResponse>(`/jobs?${params.toString()}`, signal)
    },
    getNextPageParam: (last) => (last.offset + last.items.length < last.total ? last.offset + last.items.length : undefined),
    placeholderData: keepPreviousData,
  })
}

export function useJob(id: string) {
  return useQuery({
    queryKey: [...jobsKey, 'detail', id],
    queryFn: ({ signal }) => api.get<JobDetail>(`/jobs/${id}`, signal),
  })
}

/** Takes a job out of every loaded list at once, so it leaves the screen before the lists reload. */
function dropFromLists(queryClient: QueryClient, id: string) {
  queryClient.setQueriesData<InfiniteData<JobListResponse>>({ queryKey: [...jobsKey, 'list'] }, (data) =>
    data ? { ...data, pages: data.pages.map((page) => ({ ...page, items: page.items.filter((item) => item.id !== id) })) } : data,
  )
}

/**
 * Lists reload in the background: each API call costs a long round trip, so a button
 * that waited for them would stay busy for one more call per loaded page.
 */
function refreshLists(queryClient: QueryClient) {
  void queryClient.invalidateQueries({ queryKey: jobsKey })
}

export function useArchive(id: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (body: { reason: ArchiveReason; note: string }) => api.put(`/jobs/${id}/archive`, body),
    onSuccess: () => {
      dropFromLists(queryClient, id)
      refreshLists(queryClient)
    },
  })
}

export function useRestore(id: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: () => api.delete(`/jobs/${id}/archive`),
    onSuccess: async () => {
      dropFromLists(queryClient, id)
      refreshLists(queryClient)
      // The open drawer shows the job as restored only after its detail reloads.
      await queryClient.refetchQueries({ queryKey: [...jobsKey, 'detail', id] })
    },
  })
}

export interface AddLinkRequest {
  url: string
  title?: string
  company?: string
  location?: string
  description?: string
}

export function useAddLink() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (body: AddLinkRequest) => api.post<{ id: string; fetched: boolean }>('/jobs/links', body),
    onSuccess: () => refreshLists(queryClient),
  })
}
