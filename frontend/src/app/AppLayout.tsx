import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { Link, Outlet, useLocation, useNavigate } from 'react-router'
import { ReauthProvider } from '../features/account/ReauthProvider'
import { STORAGE_KEY } from '../features/assistant/storage'
import { useMe } from '../features/auth/api'
import { DockProvider } from '../features/messages/DockProvider'
import { MessagesDock } from '../features/messages/MessagesDock'
import { NotificationBell } from '../features/notifications/NotificationBell'
import { api } from '../lib/api'
import { Wordmark } from '../ui/Logo'
import { icons } from './navIcons'
import { Sidebar } from './Sidebar'
import styles from './AppLayout.module.css'

export function AppLayout() {
  const me = useMe().data
  const navigate = useNavigate()
  const { pathname } = useLocation()
  const queryClient = useQueryClient()
  const [menuOpen, setMenuOpen] = useState(false)
  const logout = useMutation({
    mutationFn: () => api.post('/auth/logout'),
    onSuccess: () => {
      queryClient.clear()
      sessionStorage.removeItem(STORAGE_KEY)
      navigate('/login', { replace: true })
    },
  })

  // Phones: Escape closes the menu.
  useEffect(() => {
    if (!menuOpen) return
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setMenuOpen(false)
    }
    document.addEventListener('keydown', onKey)
    return () => document.removeEventListener('keydown', onKey)
  }, [menuOpen])

  const inSettings = pathname.startsWith('/configuracoes')

  const inHelp = pathname.startsWith('/ajuda')
  const inProfile = pathname.startsWith('/perfil')

  return (
    <ReauthProvider>
      <DockProvider>
        <div className={styles.shell}>
          <Sidebar isAdmin={me?.role === 'admin'} onLogout={() => logout.mutate()} loggingOut={logout.isPending} mobileOpen={menuOpen} onCloseMobile={() => setMenuOpen(false)} />
          {menuOpen && <div className={styles.backdrop} onClick={() => setMenuOpen(false)} aria-hidden="true" />}
          <div className={styles.column}>
            <header className={styles.topbar}>
              <div className={styles.mobileOnly}>
                <button type="button" className={styles.iconButton} onClick={() => setMenuOpen(true)} aria-label="Abrir menu" aria-expanded={menuOpen}>
                  {icons.menu}
                </button>
                <Link to="/" className={styles.brand} aria-label="rolehound, vagas">
                  <Wordmark size={24} />
                </Link>
              </div>
              <div className={styles.account}>
                <Link
                  to="/ajuda"
                  className={inHelp ? `${styles.iconButton} ${styles.current}` : styles.iconButton}
                  aria-label="Ajuda e perguntas frequentes"
                  aria-current={inHelp ? 'page' : undefined}
                  title="Ajuda"
                >
                  {icons.help}
                </Link>
                <NotificationBell />
                <Link
                  to="/configuracoes"
                  className={inSettings ? `${styles.iconButton} ${styles.current}` : styles.iconButton}
                  aria-label="Configurações"
                  aria-current={inSettings ? 'page' : undefined}
                  title="Configurações"
                >
                  {icons.settings}
                </Link>
                <Link
                  to="/perfil"
                  className={inProfile ? `${styles.profile} ${styles.profileCurrent}` : styles.profile}
                  aria-label="Seu perfil"
                  aria-current={inProfile ? 'page' : undefined}
                  title={me ? `Seu perfil · ${me.username}` : 'Seu perfil'}
                >
                  <span className={styles.avatar} aria-hidden="true">
                    {me?.username[0]?.toUpperCase() ?? ''}
                  </span>
                </Link>
              </div>
            </header>
            <main className={styles.content}>
              <Outlet />
            </main>
          </div>
        </div>
        <MessagesDock />
      </DockProvider>
    </ReauthProvider>
  )
}
