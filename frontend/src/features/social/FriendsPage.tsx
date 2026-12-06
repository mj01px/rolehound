import { Link } from 'react-router'
import { errorMessage } from '../../lib/api'
import { Alert } from '../../ui/Alert'
import { Button } from '../../ui/Button'
import { displayName, useBefriend, usePeople, useUnfriend, type PersonSummary, type Relation } from './api'
import styles from './social.module.css'

const groups: { relation: Relation; title: string }[] = [
  { relation: 'received', title: 'Pedidos de amizade' },
  { relation: 'friends', title: 'Amigos' },
  { relation: 'sent', title: 'Pedidos enviados' },
  { relation: 'none', title: 'Outras pessoas no Rolehound' },
]

/** Amigos: requests first, then friends with their unread messages, then everyone else in the app. */
export function FriendsPage() {
  const people = usePeople()
  const list = people.data ?? []

  return (
    <div className={styles.page}>
      <div className={styles.heading}>
        <h1 className={styles.title}>Amigos</h1>
        <p className={styles.lead}>
          Amigos trocam mensagens e mandam vagas um para o outro. Quem não é seu amigo vê só o que você escolheu mostrar em{' '}
          <Link to="/configuracoes#perfil-publico">Perfil público</Link>.
        </p>
      </div>
      {people.isError && <Alert>{errorMessage(people.error)}</Alert>}
      {people.data && list.length === 0 && <p className={styles.empty}>Ainda não tem mais ninguém no Rolehound.</p>}
      {groups.map((group) => {
        const items = list.filter((person) => person.relation === group.relation)
        if (items.length === 0) return null
        return (
          <section key={group.relation} className={styles.group} aria-label={group.title}>
            <h2 className={styles.groupTitle}>{group.title}</h2>
            <ul className={styles.list}>
              {items.map((person) => (
                <PersonRow key={person.username} person={person} />
              ))}
            </ul>
          </section>
        )
      })}
    </div>
  )
}

function PersonRow({ person }: { person: PersonSummary }) {
  const meta = [person.headline, person.location].filter(Boolean).join(' · ')
  return (
    <li className={styles.person}>
      <Link to={`/amigos/${person.username}`} className={styles.personLink}>
        <span className={styles.avatar} aria-hidden="true">
          {displayName(person).replace('@', '')[0]?.toUpperCase()}
        </span>
        <span className={styles.personText}>
          <span className={styles.personName}>
            {displayName(person)}
            {person.name && <span className={styles.personMeta}> @{person.username}</span>}
          </span>
          {meta && <span className={styles.personMeta}>{meta}</span>}
        </span>
      </Link>
      {person.unread > 0 && (
        <span className={styles.badge} title="Mensagens não lidas">
          {person.unread}
        </span>
      )}
      {person.relation === 'received' && <AnswerRequest username={person.username} />}
    </li>
  )
}

function AnswerRequest({ username }: { username: string }) {
  const accept = useBefriend(username)
  const decline = useUnfriend(username)
  return (
    <span className={styles.rowActions}>
      <Button variant="ghost" onClick={() => decline.mutate()} disabled={decline.isPending || accept.isPending}>
        Recusar
      </Button>
      <Button onClick={() => accept.mutate()} disabled={decline.isPending || accept.isPending}>
        Aceitar
      </Button>
    </span>
  )
}
