import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { errorMessage } from '../../lib/api'
import { Alert } from '../../ui/Alert'
import { Button } from '../../ui/Button'
import { displayName, useBefriend, usePerson, useUnfriend, type PersonProfile } from './api'
import styles from './social.module.css'

/** One person: the profile they let you see and the friendship. Conversations live in the Mensagens bar. */
export function PersonPage() {
  const { username = '' } = useParams()
  const person = usePerson(username)

  return (
    <div className={styles.page}>
      <Link to="/amigos" className={styles.back}>
        ← Amigos
      </Link>
      {person.isError && <Alert>{errorMessage(person.error)}</Alert>}
      {person.data && <ProfileCard person={person.data} />}
    </div>
  )
}

/** The profile: who the person is, how many friends they have, the friendship button and their skills. */
function ProfileCard({ person }: { person: PersonProfile }) {
  const friends = person.friends === 1 ? '1 amigo' : `${person.friends} amigos`
  return (
    <>
      <section className={styles.profileHead} aria-label="Perfil">
        <span className={styles.profileAvatar} aria-hidden="true">
          {displayName(person).replace('@', '')[0]?.toUpperCase()}
        </span>
        <div className={styles.profileText}>
          <h1 className={styles.profileName}>{displayName(person)}</h1>
          <p className={styles.cardSub}>
            {person.name && <span className={styles.mono}>@{person.username}</span>}
            {person.name && ' · '}
            {friends}
          </p>
        </div>
        <FriendshipActions person={person} />
      </section>
      <section className={styles.card} aria-labelledby="skills-title">
        <h2 id="skills-title" className={styles.cardTitle}>
          Habilidades
        </h2>
        {person.skills.length > 0 ? (
          <ul className={styles.chips}>
            {person.skills.map((skill) => (
              <li key={skill} className={styles.chip}>
                {skill}
              </li>
            ))}
          </ul>
        ) : (
          <p className={styles.hint}>{person.relation === 'friends' ? 'Nenhuma habilidade no Dossier ainda.' : 'Essa pessoa mostra as habilidades só para amigos.'}</p>
        )}
      </section>
    </>
  )
}

function FriendshipActions({ person }: { person: PersonProfile }) {
  const befriend = useBefriend(person.username)
  const unfriend = useUnfriend(person.username)
  const [confirming, setConfirming] = useState(false)
  const busy = befriend.isPending || unfriend.isPending

  return (
    <>
      {(befriend.isError || unfriend.isError) && <Alert>{errorMessage(befriend.error ?? unfriend.error)}</Alert>}
      <div className={styles.actions}>
        {person.relation === 'none' && (
          <Button onClick={() => befriend.mutate()} disabled={busy}>
            Pedir amizade
          </Button>
        )}
        {person.relation === 'sent' && (
          <>
            <Button variant="ghost" onClick={() => unfriend.mutate()} disabled={busy}>
              Cancelar pedido
            </Button>
            <p className={styles.hint}>Pedido enviado. Ainda sem resposta.</p>
          </>
        )}
        {person.relation === 'received' && (
          <>
            <Button onClick={() => befriend.mutate()} disabled={busy}>
              Aceitar amizade
            </Button>
            <Button variant="ghost" onClick={() => unfriend.mutate()} disabled={busy}>
              Recusar
            </Button>
          </>
        )}
        {person.relation === 'friends' &&
          (confirming ? (
            <>
              <Button variant="danger" onClick={() => unfriend.mutate()} disabled={busy}>
                Desfazer amizade
              </Button>
              <Button variant="ghost" onClick={() => setConfirming(false)} disabled={busy}>
                Manter
              </Button>
            </>
          ) : (
            <Button variant="ghost" onClick={() => setConfirming(true)}>
              Desfazer amizade
            </Button>
          ))}
      </div>
    </>
  )
}
