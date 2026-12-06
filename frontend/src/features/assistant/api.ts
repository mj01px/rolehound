import { api } from '../../lib/api'

export type InterviewKind = 'general' | 'hr' | 'technical' | 'manager' | 'case'

export interface InterviewPromptForm {
  kind: InterviewKind
  language: 'pt' | 'en'
  notes: string
}

/** Builds the interview prompt on the server. No AI is called, so it costs nothing. */
export const interviewPrompt = (jobId: string, form: InterviewPromptForm) => api.post<{ prompt: string }>(`/jobs/${jobId}/interview-prompt`, form)

/** The AI's answer, or, when only the prompt was asked for, that prompt. */
export interface AssistantReply {
  answer: string | null
  model: string | null
  prompt: string | null
}

export interface ApplicationForm {
  task: 'questions' | 'email'
  questions: string
  language: 'pt' | 'en'
}

/** A question about one job, answered only from its text. */
export const askAboutJob = (jobId: string, form: { question: string; promptOnly: boolean }) => api.post<AssistantReply>(`/jobs/${jobId}/assistant/question`, form)

/** Answers for an application form, or the application email, only from the Dossier. */
export const applicationHelp = (jobId: string, form: ApplicationForm & { promptOnly: boolean }) => api.post<AssistantReply>(`/jobs/${jobId}/assistant/application`, form)

/** A question about the app, answered from the help center's questions. */
export const askHelp = (form: { question: string; faq: string; promptOnly: boolean }) => api.post<AssistantReply>('/assistant/help', form)
