import { lazy, Suspense } from 'react'
import { Navigate, Outlet, useLocation } from 'react-router'
import { useMe } from '../features/auth/api'

const LandingPage = lazy(() => import('../features/landing/LandingPage').then((m) => ({ default: m.LandingPage })))

/** Pages behind a session. The API enforces the same; this only avoids flashing private screens. */
export function RequireAuth({ admin = false }: { admin?: boolean }) {
  const me = useMe()
  const { pathname } = useLocation()

  if (me.isPending) {
    return null
  }

  // Without a session the home address is the public landing page; anything else asks to sign in.
  if (!me.data) {
    return pathname === '/' ? (
      <Suspense fallback={null}>
        <LandingPage />
      </Suspense>
    ) : (
      <Navigate to="/login" replace />
    )
  }

  // Until onboarding ends, the API refuses the rest of the app (FR-ONB-01); go straight there.
  if (!me.data.onboarded && pathname !== '/configuracao-inicial') {
    return <Navigate to="/configuracao-inicial" replace />
  }

  // New terms: the API refuses the app until they are accepted, so ask first.
  if (me.data.onboarded && !me.data.termsAccepted && pathname !== '/aceite-termos') {
    return <Navigate to="/aceite-termos" replace />
  }

  if (admin && me.data.role !== 'admin') {
    return <Navigate to="/" replace />
  }

  return <Outlet />
}

/** Sign-in pages for people without a session; signed-in people go home. */
export function RequireGuest() {
  const me = useMe()

  if (me.isPending) {
    return null
  }

  return me.data ? <Navigate to="/" replace /> : <Outlet />
}
