import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
import { useMatch } from 'react-router'
import { errorMessage } from '../../lib/api'
import { applicationHelp, askAboutJob, askHelp, interviewPrompt, type ApplicationForm, type AssistantReply, type InterviewKind } from './api'
import { FAQ_ITEMS, FAQ_TEXT, faqMatches } from './faqMatch'
import { useJobChoice, type Opened } from './jobChoices'
import { CopyButton, PromptBox } from './parts'
import { STORAGE_KEY } from './storage'
import styles from '../messages/messages.module.css'

type Mode = 'interview' | 'apply' | 'job'
type Language = 'pt' | 'en'

/** Where the conversation is: what the next chip or message answers. */
type Step =
  | { name: 'menu' }
  | { name: 'pickJob'; mode: Mode }
  | { name: 'interviewKind'; jobId: string }
  | { name: 'interviewLanguage'; jobId: string; kind: InterviewKind }
  | { name: 'interviewNotes'; jobId: string; kind: InterviewKind; language: Language }
  | { name: 'applyTask'; jobId: string }
  | { name: 'applyLanguage'; jobId: string; task: ApplicationForm['task'] }
  | { name: 'applyText'; jobId: string; task: ApplicationForm['task']; language: Language }
  | { name: 'jobAsk'; jobId: string }
  | { name: 'help'; question: string }

type Action =
  | { type: 'mode'; mode: Mode | 'help' }
  | { type: 'job'; jobId: string }
  | { type: 'kind'; kind: InterviewKind }
  | { type: 'language'; language: Language }
  | { type: 'task'; task: ApplicationForm['task'] }
  | { type: 'skip' }
  | { type: 'helpAi'; promptOnly: boolean }
  | { type: 'otherJob' }
  | { type: 'restart' }

interface Chip {
  label: string
  action: Action
}

interface Message {
  id: number
  from: 'me' | 'bot'
  text?: string
  error?: boolean
  faq?: string[]
  reply?: AssistantReply
  prompt?: string
  chips?: Chip[]
}

interface Saved {
  messages: Message[]
  step: Step
}

/** Message ids only need to be unique within the conversation. */
let sequence = Date.now()
const nextId = () => ++sequence

const menuChips: Chip[] = [
  { label: 'Fui chamado para entrevista', action: { type: 'mode', mode: 'interview' } },
  { label: 'Estou me candidatando', action: { type: 'mode', mode: 'apply' } },
  { label: 'Perguntas sobre uma vaga', action: { type: 'mode', mode: 'job' } },
  { label: 'Dúvida sobre o Rolehound', action: { type: 'mode', mode: 'help' } },
]

/** What each path delivers, said before the first question so nobody finds out only at the end. */
const INTROS: Record<Mode, string> = {
  interview:
    'Vou montar um treino de entrevista: um prompt que você cola no ChatGPT, no Gemini ou na IA que já usa, e lá ela faz o papel do entrevistador, com a vaga e a sua carreira. Não gasta o seu crédito.',
  apply: 'Escrevo as respostas do formulário ou o e-mail de candidatura, só com o que está no seu Dossier. Nada inventado.',
  job: 'Respondo o que você quiser saber de uma vaga: salário, modelo de trabalho, requisitos. Só com o que está escrito nela.',
}

const restartChip: Chip = { label: 'Quero outra coisa', action: { type: 'restart' } }

const kindChips: Chip[] = (
  [
    ['general', 'Ainda não sei'],
    ['hr', 'RH ou recrutador'],
    ['technical', 'Técnica'],
    ['manager', 'Com o gestor'],
    ['case', 'Case ou live coding'],
  ] as const
).map(([kind, label]) => ({ label, action: { type: 'kind', kind } }))

const languageChips: Chip[] = [
  { label: 'Português', action: { type: 'language', language: 'pt' } },
  { label: 'Inglês', action: { type: 'language', language: 'en' } },
]

const taskChips: Chip[] = [
  { label: 'Responder perguntas do formulário', action: { type: 'task', task: 'questions' } },
  { label: 'Escrever o e-mail de candidatura', action: { type: 'task', task: 'email' } },
]

const welcome = (): Message => ({
  id: nextId(),
  from: 'bot',
  text: 'Oi, eu sou o Hound. Te ajudo com entrevista, candidatura e dúvidas sobre uma vaga ou sobre o Rolehound. Por onde a gente começa?',
  chips: menuChips,
})

function load(): Saved {
  try {
    const raw = sessionStorage.getItem(STORAGE_KEY)
    if (raw) return JSON.parse(raw) as Saved
  } catch {
    // A damaged or unreadable copy only means starting over.
  }
  return { messages: [welcome()], step: { name: 'menu' } }
}

/**
 * Hound, the assistant as a chat contact with a voice of its own: it asks one thing at a time, with chips for the choices,
 * and each request is a separate call with no memory of the ones before.
 */
export function AssistantChat() {
  const jobMatch = useMatch('/vagas/:id')
  const funnelMatch = useMatch('/funil/:id')
  const opened: Opened = jobMatch?.params.id ? { jobId: jobMatch.params.id } : funnelMatch?.params.id ? { applicationId: funnelMatch.params.id } : null
  const choice = useJobChoice(opened)
  const [state, setState] = useState<Saved>(load)
  const [draft, setDraft] = useState('')
  const [promptOnly, setPromptOnly] = useState(false)
  const [busy, setBusy] = useState(false)
  const list = useRef<HTMLOListElement>(null)
  const { messages, step } = state

  useEffect(() => {
    sessionStorage.setItem(STORAGE_KEY, JSON.stringify(state))
    const element = list.current
    if (element) element.scrollTop = element.scrollHeight
  }, [state])

  const jobLabel = (jobId: string) => choice.choices.find((c) => c.value === jobId)?.label ?? 'Vaga'

  const say = (added: Message[], next: Step) => setState((current) => ({ messages: [...current.messages, ...added], step: next }))
  const me = (text: string): Message => ({ id: nextId(), from: 'me', text })
  const bot = (message: Omit<Message, 'id' | 'from'>): Message => ({ id: nextId(), from: 'bot', ...message })

  const askForJob = (mode: Mode, mine: Message, intro = true): void => {
    if (choice.choices.length === 0) {
      say(
        [
          mine,
          bot({ text: 'Ainda não achei rastro de vaga sua: nada no funil e nenhuma aberta agora. Abre uma vaga ou coloca uma no funil e me chama de novo.', chips: [restartChip] }),
        ],
        { name: 'menu' },
      )
      return
    }
    const chips = choice.choices.slice(0, 8).map((c) => ({ label: c.label, action: { type: 'job', jobId: c.value } as Action }))
    say([mine, bot({ text: intro ? `${INTROS[mode]}\n\nQual vaga?` : 'Qual vaga?', chips })], { name: 'pickJob', mode })
  }

  /** Runs a call, shows its answer, or the error with the same step, so the person can try again. */
  const call = async (mine: Message | null, run: () => Promise<Message>, next: Step, retry?: Chip[]) => {
    if (mine) say([mine], step)
    setBusy(true)
    try {
      const answer = await run()
      say([answer], next)
    } catch (err) {
      say([bot({ text: errorMessage(err), error: true, chips: retry })], step)
    } finally {
      setBusy(false)
    }
  }

  const replyMessage = (reply: AssistantReply, chips: Chip[]) => bot({ reply, chips })

  const act = (chip: Chip) => {
    const action = chip.action
    const mine = me(chip.label)
    switch (action.type) {
      case 'restart':
        setPromptOnly(false)
        say([mine, { ...welcome(), text: 'Fechado. O que mais você quer que eu fareje?' }], { name: 'menu' })
        return
      case 'mode':
        if (action.mode === 'help') {
          say(
            [
              mine,
              bot({
                text: 'Manda a dúvida sobre o Rolehound. Primeiro eu procuro nas perguntas frequentes, sem gastar nada. Se não estiver lá, te ofereço perguntar à IA da sua chave ou montar um prompt para outra IA.',
              }),
            ],
            { name: 'menu' },
          )
          return
        }
        askForJob(action.mode, mine)
        return
      case 'otherJob':
        askForJob('job', mine, false)
        return
      case 'job': {
        if (step.name !== 'pickJob') return
        const picked = me(jobLabel(action.jobId))
        if (step.mode === 'interview')
          say([picked, bot({ text: 'Boa, entrevista marcada é bom sinal. Que tipo de entrevista vai ser?', chips: kindChips })], { name: 'interviewKind', jobId: action.jobId })
        if (step.mode === 'apply') say([picked, bot({ text: 'Vamos nessa. Do que você precisa?', chips: taskChips })], { name: 'applyTask', jobId: action.jobId })
        if (step.mode === 'job')
          say(
            [
              picked,
              bot({
                text: 'Pode perguntar sobre ela. Respondo só com o que está escrito na vaga; se ela não disser, eu te aviso em vez de chutar.\n\nIsso usa a IA da sua chave da OpenRouter e gasta o seu crédito lá. Para não gastar, ative Só gerar o prompt aqui embaixo: eu monto o pedido e você cola no ChatGPT, no Gemini ou na IA que já usa.',
                chips: [restartChip],
              }),
            ],
            {
              name: 'jobAsk',
              jobId: action.jobId,
            },
          )
        return
      }
      case 'kind':
        if (step.name !== 'interviewKind') return
        say([mine, bot({ text: 'E em que idioma?', chips: languageChips })], { name: 'interviewLanguage', jobId: step.jobId, kind: action.kind })
        return
      case 'language':
        if (step.name === 'interviewLanguage') {
          say(
            [
              mine,
              bot({
                text: 'Me conta o que você já sabe dessa entrevista, que eu levo em conta. Ex.: desenho no Excalidraw e live coding com o gestor. Se não souber, toca em Pular.',
                chips: [{ label: 'Pular', action: { type: 'skip' } }],
              }),
            ],
            { name: 'interviewNotes', jobId: step.jobId, kind: step.kind, language: action.language },
          )
        }
        if (step.name === 'applyLanguage') {
          const text =
            step.task === 'questions'
              ? 'Cola aqui as perguntas do formulário, uma por linha. Respondo só com o que está no seu Dossier; o que ele não mostra eu marco como [FALTA: ...] para você completar.\n\nIsso usa a IA da sua chave da OpenRouter e gasta o seu crédito lá. Para não gastar, ative Só gerar o prompt aqui embaixo: eu monto o pedido e você cola no ChatGPT, no Gemini ou na IA que já usa.'
              : 'Quer que eu destaque algo no e-mail? Escreve aqui ou toca em Pular.\n\nIsso usa a IA da sua chave da OpenRouter e gasta o seu crédito lá. Para não gastar, ative Só gerar o prompt aqui embaixo: eu monto o pedido e você cola no ChatGPT, no Gemini ou na IA que já usa.'
          const chips = step.task === 'email' ? [{ label: 'Pular', action: { type: 'skip' } } as Chip] : undefined
          say([mine, bot({ text, chips })], { name: 'applyText', jobId: step.jobId, task: step.task, language: action.language })
        }
        return
      case 'task':
        if (step.name !== 'applyTask') return
        say([mine, bot({ text: 'E em que idioma?', chips: languageChips })], { name: 'applyLanguage', jobId: step.jobId, task: action.task })
        return
      case 'skip':
        submit('', mine)
        return
      case 'helpAi':
        if (step.name !== 'help') return
        void call(
          mine,
          async () => replyMessage(await askHelp({ question: step.question, faq: FAQ_TEXT, promptOnly: action.promptOnly }), [restartChip]),
          { name: 'menu' },
          helpChips,
        )
        return
    }
  }

  const helpChips: Chip[] = [
    { label: 'Perguntar à IA', action: { type: 'helpAi', promptOnly: false } },
    { label: 'Gerar prompt para outra IA', action: { type: 'helpAi', promptOnly: true } },
  ]

  /** A typed message (or Pular): what it means depends on the step. */
  const submit = (text: string, mine: Message) => {
    if (step.name === 'interviewNotes') {
      const { jobId, kind, language } = step
      void call(
        mine,
        async () => {
          const { prompt } = await interviewPrompt(jobId, { kind, language, notes: text })
          return bot({
            prompt,
            text: 'Pronto, montei o seu treino. Cola no ChatGPT, no Gemini ou na IA que você usa: vai a vaga, o que já rolou no processo e a sua carreira do Dossier, sem os seus contatos.',
            chips: [restartChip],
          })
        },
        { name: 'menu' },
      )
      return
    }

    if (step.name === 'applyText') {
      const { jobId, task, language } = step
      void call(
        mine,
        async () =>
          replyMessage(await applicationHelp(jobId, { task, language, questions: text, promptOnly }), [
            { label: 'Mais ajuda com essa vaga', action: { type: 'job', jobId } },
            restartChip,
          ]),
        { name: 'pickJob', mode: 'apply' },
      )
      return
    }

    if (step.name === 'jobAsk') {
      const { jobId } = step
      void call(
        mine,
        async () => replyMessage(await askAboutJob(jobId, { question: text, promptOnly }), [{ label: 'Trocar de vaga', action: { type: 'otherJob' } }, restartChip]),
        step,
      )
      return
    }

    // Anywhere else, a typed message is a question about the app: the help center first.
    const matches = faqMatches(text)
    say(
      [
        mine,
        bot({
          text: matches.length > 0 ? 'Farejei isso nas perguntas frequentes:' : 'Não achei nada nas perguntas frequentes. Quer que eu pergunte à IA?',
          faq: matches.map((item) => item.q),
          chips: helpChips,
        }),
      ],
      { name: 'help', question: text },
    )
  }

  const needsChip = ['pickJob', 'interviewKind', 'interviewLanguage', 'applyTask', 'applyLanguage'].includes(step.name)
  const usesAi = step.name === 'jobAsk' || step.name === 'applyText'
  const required = step.name === 'applyText' && step.task === 'questions'

  const send = () => {
    const text = draft.trim()
    if (!text || busy || needsChip) return
    setDraft('')
    submit(text, me(text))
  }

  const onKey = (event: KeyboardEvent<HTMLTextAreaElement>) => {
    if (event.key === 'Enter' && !event.shiftKey) {
      event.preventDefault()
      send()
    }
  }

  const last = messages[messages.length - 1]

  return (
    <div className={styles.conversation}>
      <ol ref={list} className={styles.messages} aria-live="polite">
        {messages.map((message) => (
          <li key={message.id} className={message.from === 'me' ? `${styles.message} ${styles.mine}` : message.error ? `${styles.message} ${styles.messageError}` : styles.message}>
            {message.text && <span className={styles.messageText}>{message.text}</span>}
            {message.faq && message.faq.length > 0 && <FaqList questions={message.faq} />}
            {message.prompt && <PromptAnswer prompt={message.prompt} />}
            {message.reply && <ReplyAnswer reply={message.reply} />}
            {message.chips && (
              <span className={styles.chips}>
                {message.chips.map((chip) => (
                  <button key={chip.label} type="button" className={styles.chip} disabled={message !== last || busy} onClick={() => act(chip)}>
                    {chip.label}
                  </button>
                ))}
              </span>
            )}
          </li>
        ))}
        {busy && <li className={`${styles.message} ${styles.typing}`}>Farejando...</li>}
      </ol>
      <div className={styles.compose}>
        {usesAi && (
          <button
            type="button"
            className={promptOnly ? `${styles.promptToggle} ${styles.promptToggleOn}` : styles.promptToggle}
            aria-pressed={promptOnly}
            onClick={() => setPromptOnly((on) => !on)}
            title="Em vez de perguntar à IA, monta o prompt para colar no ChatGPT, no Gemini ou em outra IA, sem gastar crédito"
          >
            Só gerar o prompt
          </button>
        )}
        <div className={styles.composeRow}>
          <textarea
            className={styles.input}
            rows={2}
            maxLength={step.name === 'applyText' ? 4000 : step.name === 'interviewNotes' ? 1000 : 500}
            value={draft}
            disabled={needsChip}
            onChange={(event) => setDraft(event.target.value)}
            onKeyDown={onKey}
            placeholder={needsChip ? 'Escolha uma opção acima' : required ? 'Cole as perguntas, uma por linha' : 'Escreva uma mensagem'}
            aria-label="Mensagem para o Hound"
          />
          <button type="button" className={styles.send} onClick={send} disabled={busy || needsChip || draft.trim().length === 0} aria-label="Enviar">
            <SendIcon />
          </button>
        </div>
      </div>
    </div>
  )
}

function FaqList({ questions }: { questions: string[] }) {
  return (
    <span className={styles.faq}>
      {questions.map((q) => {
        const item = FAQ_ITEMS.find((entry) => entry.item.q === q)?.item
        return item ? (
          <details key={q} className={styles.faqItem}>
            <summary>{item.q}</summary>
            <div className={styles.faqAnswer}>{item.a}</div>
          </details>
        ) : null
      })}
    </span>
  )
}

function PromptAnswer({ prompt }: { prompt: string }) {
  return (
    <span className={styles.answerBlock}>
      <PromptBox prompt={prompt} />
      <span className={styles.answerFoot}>
        <CopyButton text={prompt} label="Copiar prompt" />
      </span>
    </span>
  )
}

function ReplyAnswer({ reply }: { reply: AssistantReply }) {
  if (reply.answer === null) return <PromptAnswer prompt={reply.prompt ?? ''} />
  return (
    <span className={styles.answerBlock}>
      <span className={styles.messageText}>{reply.answer}</span>
      <span className={styles.answerFoot}>
        <span className={styles.answerNote}>Respondido por {reply.model ?? 'IA'}. Confira antes de usar.</span>
        <CopyButton text={reply.answer} label="Copiar" />
      </span>
    </span>
  )
}

export function SendIcon() {
  return (
    <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
      <path d="M14.5 21.7a.5.5 0 0 0 .9-.1L22 2.6a.5.5 0 0 0-.6-.6L2.4 8.6a.5.5 0 0 0-.1.9l7.9 3.2a2 2 0 0 1 1.1 1.1z" />
      <path d="m21.9 2.1-10.9 10.9" />
    </svg>
  )
}
