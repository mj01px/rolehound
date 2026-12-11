import { createBrowserRouter, Navigate } from 'react-router'
import { LoginPage } from '../features/auth/LoginPage'
import { TwoFactorPage } from '../features/auth/TwoFactorPage'
import { JobsPage } from '../features/jobs/JobsPage'
import { AppLayout } from './AppLayout'
import { RequireAuth, RequireGuest } from './RequireAuth'
import type { ComponentType } from 'react'

/**
 * A page loaded only when it is first opened, so the first screen does not download Admin, Help,
 * the funnel and the rest. The list of jobs and sign-in stay in the main bundle, as they open
 * first; the job drawer loads with the first job opened.
 */
const page = (load: () => Promise<ComponentType>) => async () => ({ Component: await load() })

// Paths are in Portuguese: people see them. The exception is /login, the address people type
// by habit. Links in emails point to /acesso, /nova-senha and /confirmar-email.
export const router = createBrowserRouter([
  {
    element: <RequireGuest />,
    children: [
      { path: '/login', element: <LoginPage /> },
      { path: '/login/verificacao', element: <TwoFactorPage /> },
      // Old sign-in address, kept for saved links.
      { path: '/entrar/*', element: <Navigate to="/login" replace /> },
      { path: '/esqueci-senha', lazy: page(() => import('../features/auth/PasswordResetPages').then((m) => m.ForgotPasswordPage)) },
      { path: '/esqueci-senha/enviado', lazy: page(() => import('../features/auth/PasswordResetPages').then((m) => m.ForgotPasswordSentPage)) },
    ],
  },
  { path: '/acesso', lazy: page(() => import('../features/auth/AccessPage').then((m) => m.AccessPage)) },
  { path: '/nova-senha', lazy: page(() => import('../features/auth/PasswordResetPages').then((m) => m.ResetPasswordPage)) },
  { path: '/confirmar-email', lazy: page(() => import('../features/auth/ConfirmEmailPage').then((m) => m.ConfirmEmailPage)) },
  { path: '/termos', lazy: page(() => import('../features/legal/TermsPage').then((m) => m.TermsPage)) },
  { path: '/privacidade', lazy: page(() => import('../features/legal/PrivacyPage').then((m) => m.PrivacyPage)) },
  // Public: people who cannot sign in need it most.
  { path: '/ajuda', lazy: page(() => import('../features/help/HelpPage').then((m) => m.HelpPage)) },
  {
    element: <RequireAuth />,
    children: [
      { path: '/configuracao-inicial', lazy: page(() => import('../features/onboarding/OnboardingPage').then((m) => m.OnboardingPage)) },
      { path: '/aceite-termos', lazy: page(() => import('../features/legal/AcceptPage').then((m) => m.AcceptPage)) },
      {
        element: <AppLayout />,
        children: [
          // The job detail opens over the list, so the list stays where it was.
          {
            path: '/',
            element: <JobsPage />,
            children: [{ path: 'vagas/:id', lazy: page(() => import('../features/jobs/JobDrawer').then((m) => m.JobDrawer)) }],
          },
          { path: '/funil', lazy: page(() => import('../features/funnel/FunnelPage').then((m) => m.FunnelPage)) },
          { path: '/funil/:id', lazy: page(() => import('../features/funnel/ApplicationPage').then((m) => m.ApplicationPage)) },
          { path: '/empresas', lazy: page(() => import('../features/companies/CompaniesPage').then((m) => m.CompaniesPage)) },
          {
            path: '/empresas/:companyId',
            lazy: page(() => import('../features/companies/CompanyPage').then((m) => m.CompanyPage)),
            children: [{ path: 'vagas/:id', lazy: page(() => import('../features/jobs/JobDrawer').then((m) => m.JobDrawer)) }],
          },
          { path: '/qualidade', lazy: page(() => import('../features/accuracy/AccuracyPage').then((m) => m.AccuracyPage)) },
          { path: '/amigos', lazy: page(() => import('../features/social/FriendsPage').then((m) => m.FriendsPage)) },
          { path: '/amigos/:username', lazy: page(() => import('../features/social/PersonPage').then((m) => m.PersonPage)) },
          { path: '/configuracoes', lazy: page(() => import('../features/account/SettingsPage').then((m) => m.SettingsPage)) },
          { path: '/configuracoes/dossier', lazy: page(() => import('../features/account/DossierPage').then((m) => m.DossierPage)) },
          { path: '/configuracoes/perfil', lazy: page(() => import('../features/account/ScoreProfilePage').then((m) => m.ScoreProfilePage)) },
          { path: '/perfil', lazy: page(() => import('../features/account/ProfilePage').then((m) => m.ProfilePage)) },
          {
            element: <RequireAuth admin />,
            children: [
              { path: '/admin/usuarios', lazy: page(() => import('../features/admin/users/UsersPage').then((m) => m.UsersPage)) },
              { path: '/admin/usuarios/:id', lazy: page(() => import('../features/admin/users/UserPage').then((m) => m.UserPage)) },
              { path: '/admin/fontes', lazy: page(() => import('../features/admin/sources/SourcesPage').then((m) => m.SourcesPage)) },
              { path: '/admin/fontes/leituras', lazy: page(() => import('../features/admin/sources/CollectionsPage').then((m) => m.CollectionsPage)) },
              { path: '/admin/conectores', lazy: page(() => import('../features/admin/connectors/ConnectorsPage').then((m) => m.ConnectorsPage)) },
            ],
          },
        ],
      },
    ],
  },
])
