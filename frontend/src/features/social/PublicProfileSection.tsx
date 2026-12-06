import { errorMessage } from '../../lib/api'
import { Alert } from '../../ui/Alert'
import { usePublicProfile, useSavePublicProfile, type PublicProfileSettings } from './api'
import styles from './social.module.css'
import account from '../account/account.module.css'

const fields: {
  key: keyof PublicProfileSettings
  label: string
  value: (preview: { name: string | null; headline: string | null; location: string | null; skills: string[] }) => string | null
}[] = [
  { key: 'showName', label: 'Nome', value: (p) => p.name },
  { key: 'showHeadline', label: 'Título profissional', value: (p) => p.headline },
  { key: 'showLocation', label: 'Cidade', value: (p) => p.location },
  { key: 'showSkills', label: 'Principais habilidades', value: (p) => (p.skills.length > 0 ? p.skills.slice(0, 6).join(', ') : null) },
]

/**
 * What people who are not your friends see, inside the app only. Everything starts hidden;
 * friends see the full profile. Values come from the Dossier; the funnel and scores never show.
 */
export function PublicProfileSection() {
  const profile = usePublicProfile()
  const save = useSavePublicProfile()
  const settings = profile.data?.settings

  // The server's preview: what a non-friend sees now, so only the fields that are on carry a value.
  const preview = profile.data?.preview

  return (
    <section id="perfil-publico" className={account.section} aria-labelledby="public-profile-title">
      <h2 id="public-profile-title" className={account.sectionTitle}>
        Perfil público
      </h2>
      <div className={styles.toggles}>
        <p className={styles.hint}>
          O que outras pessoas do Rolehound veem antes de serem suas amigas. Nunca fica aberto na internet. Amigos veem nome, título, cidade e habilidades. Funil,
          notas e o resto do Dossier ficam só com você.
        </p>
        {profile.isError && <Alert>{errorMessage(profile.error)}</Alert>}
        {save.isError && <Alert>{errorMessage(save.error)}</Alert>}
        {settings &&
          fields.map((field) => {
            const shown = preview ? field.value(preview) : null
            return (
              <label key={field.key} className={styles.toggle}>
                <input
                  type="checkbox"
                  checked={settings[field.key]}
                  disabled={save.isPending}
                  onChange={(event) => save.mutate({ ...settings, [field.key]: event.target.checked })}
                />
                {field.label}
                {settings[field.key] && shown && <span className={styles.toggleValue}>· {shown}</span>}
              </label>
            )
          })}
      </div>
    </section>
  )
}
