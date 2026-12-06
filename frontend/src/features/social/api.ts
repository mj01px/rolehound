import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../../lib/api'

export type Relation = 'none' | 'sent' | 'received' | 'friends'

export interface PersonSummary {
  username: string
  name: string | null
  headline: string | null
  location: string | null
  relation: Relation
  unread: number
  /** The newest message with this person, or null when you never talked. */
  last: LastMessage | null
}

/** `read`: for a message you sent, whether the friend opened it; for one you got, whether you did. */
export interface LastMessage {
  text: string
  mine: boolean
  hasJob: boolean
  createdAt: string
  read: boolean
}

export interface PersonProfile {
  username: string
  name: string | null
  headline: string | null
  location: string | null
  skills: string[]
  relation: Relation
  /** How many friends the person has. */
  friends: number
}

export interface PublicProfileSettings {
  showName: boolean
  showHeadline: boolean
  showLocation: boolean
  showSkills: boolean
}

export interface SharedJob {
  id: string
  title: string
  company: string
  location: string
}

export interface MessageItem {
  id: string
  mine: boolean
  body: string
  job: SharedJob | null
  createdAt: string
  readAt: string | null
}

const socialKey = ['social'] as const

/** Everyone in the app and the relation to each; `poll` refreshes it, for the open Mensagens bar. */
export function usePeople(poll = false) {
  return useQuery({ queryKey: [...socialKey, 'people'], queryFn: ({ signal }) => api.get<PersonSummary[]>('/people', signal), refetchInterval: poll ? 15_000 : false })
}

export function usePerson(username: string) {
  return useQuery({ queryKey: [...socialKey, 'person', username], queryFn: ({ signal }) => api.get<PersonProfile>(`/people/${encodeURIComponent(username)}`, signal) })
}

/** Unread messages and requests, for the sidebar. Checked every half minute. */
export function useSocialUnread() {
  return useQuery({
    queryKey: [...socialKey, 'unread'],
    queryFn: ({ signal }) => api.get<{ messages: number; requests: number }>('/social/unread', signal),
    // Often enough to tell about a new message quickly; it is two counts. A hidden tab waits:
    // the count refreshes when the tab comes back, and the title catches up then.
    refetchInterval: 10_000,
    refetchOnWindowFocus: true,
  })
}

/** Asks for the friendship, or accepts the one the other person asked for. */
export function useBefriend(username: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: () => api.post<PersonProfile>(`/people/${encodeURIComponent(username)}/friendship`),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: socialKey }),
  })
}

/** Cancels a request, declines one, or ends the friendship. */
export function useUnfriend(username: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: () => api.delete(`/people/${encodeURIComponent(username)}/friendship`),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: socialKey }),
  })
}

export function usePublicProfile() {
  return useQuery({
    queryKey: [...socialKey, 'public-profile'],
    queryFn: ({ signal }) => api.get<{ settings: PublicProfileSettings; preview: PersonProfile }>('/profile/public', signal),
  })
}

export function useSavePublicProfile() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (settings: PublicProfileSettings) => api.put<{ settings: PublicProfileSettings; preview: PersonProfile }>('/profile/public', settings),
    onSuccess: (data) => queryClient.setQueryData([...socialKey, 'public-profile'], data),
  })
}

export function fetchMessages(username: string, query: { after?: string; before?: string }, signal?: AbortSignal) {
  const params = new URLSearchParams()
  if (query.after) params.set('after', query.after)
  if (query.before) params.set('before', query.before)
  const suffix = params.size > 0 ? `?${params}` : ''
  return api.get<{ items: MessageItem[]; hasMore: boolean; readUpTo: string | null }>(`/people/${encodeURIComponent(username)}/messages${suffix}`, signal)
}

export function sendMessage(username: string, message: { body: string; jobId?: string }) {
  return api.post<MessageItem>(`/people/${encodeURIComponent(username)}/messages`, message)
}

export function markRead(username: string) {
  return api.post(`/people/${encodeURIComponent(username)}/messages/read`)
}

export const displayName = (person: { name: string | null; username: string }) => person.name ?? `@${person.username}`

/** "14:32" today, "05/12" before. */
export const shortTime = (iso: string) => {
  const date = new Date(iso)
  return new Date().toDateString() === date.toDateString()
    ? date.toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' })
    : date.toLocaleDateString('pt-BR', { day: '2-digit', month: '2-digit' })
}

/** What the list shows of the newest message: "Você: ..." for yours, a word for a job sent without text. */
export const lastLine = (last: LastMessage) => {
  const text = last.text || (last.hasJob ? (last.mine ? 'Enviou uma vaga' : 'Mandou uma vaga') : '')
  return last.mine ? `Você: ${text}` : text
}
