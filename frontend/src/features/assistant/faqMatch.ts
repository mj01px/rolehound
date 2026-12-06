import { CONTACT_EMAIL, TOPICS, type Question } from '../help/faq'
import { fold, textOf } from '../help/faqText'

/** Short words that say nothing about the subject, left out of the FAQ match. */
const STOP = new Set([
  'como',
  'que',
  'para',
  'uma',
  'com',
  'por',
  'onde',
  'qual',
  'quais',
  'quando',
  'porque',
  'minha',
  'meu',
  'meus',
  'minhas',
  'sobre',
  'isso',
  'esse',
  'essa',
  'tem',
  'ter',
  'posso',
  'consigo',
  'fazer',
  'faco',
  'nao',
  'sim',
  'mais',
  'dos',
  'das',
  'nos',
  'nas',
  'pra',
  'pro',
  'ele',
  'ela',
  'voce',
  'vou',
  'esta',
  'estou',
])

export const FAQ_TEXT =
  TOPICS.map((topic) => `# ${topic.title}\n` + topic.questions.map((item) => `P: ${item.q}\nR: ${textOf(item.a)}`).join('\n\n')).join('\n\n') + `\n\nContato: ${CONTACT_EMAIL}`

export const FAQ_ITEMS = TOPICS.flatMap((topic) => topic.questions.map((item) => ({ item, haystack: fold(`${item.q} ${textOf(item.a)} ${item.keywords ?? ''}`) })))

/** The questions that share the most words with what was asked, best first. */
export function faqMatches(question: string): Question[] {
  const words = [
    ...new Set(
      fold(question)
        .split(/[^a-z0-9]+/)
        .filter((word) => word.length >= 3 && !STOP.has(word)),
    ),
  ]
  if (words.length === 0) return []
  return FAQ_ITEMS.map(({ item, haystack }) => ({ item, hits: words.filter((word) => haystack.includes(word)).length }))
    .filter((match) => match.hits > 0)
    .sort((a, b) => b.hits - a.hits)
    .slice(0, 3)
    .map((match) => match.item)
}
