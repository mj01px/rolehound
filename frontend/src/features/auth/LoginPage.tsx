import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link, useLocation, useNavigate } from 'react-router'
import { api, errorMessage } from '../../lib/api'
import { Alert, Notice } from '../../ui/Alert'
import { Button } from '../../ui/Button'
import { Field } from '../../ui/Field'
import uiStyles from '../../ui/ui.module.css'
import { meKey, type LoginResponse } from './api'
import { AuthLayout } from './AuthLayout'
import styles from './auth.module.css'

export function LoginPage() {
  const navigate = useNavigate()
  const location = useLocation()
  const queryClient = useQueryClient()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const notice = (location.state as { notice?: string } | null)?.notice

  const login = useMutation({
    mutationFn: () => api.post<LoginResponse>('/auth/login', { email, password }),
    onSuccess: async (result) => {
      if (result.status === 'twoFactorRequired') {
        navigate('/login/verificacao', { state: { method: result.method } })
        return
      }
      await queryClient.invalidateQueries({ queryKey: meKey })
      navigate('/', { replace: true })
    },
  })

  const submit = (event: FormEvent) => {
    event.preventDefault()
    login.mutate()
  }

  return (
    <AuthLayout title="Entrar" subtitle="Use o e-mail do seu convite.">
      <form className={styles.form} onSubmit={submit} noValidate>
        {notice && <Notice>{notice}</Notice>}
        {login.isError && <Alert>{errorMessage(login.error)}</Alert>}
        <div className={styles.fields}>
          <Field label="E-mail" type="email" autoComplete="email" placeholder="voce@exemplo.com" value={email} onChange={(e) => setEmail(e.target.value)} required />
          <Field
            label="Senha"
            type="password"
            autoComplete="current-password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            aside={
              <Link to="/esqueci-senha" className={uiStyles.link}>
                Esqueci a senha
              </Link>
            }
            required
          />
        </div>
        <Button type="submit" size="large" block disabled={login.isPending || !email || !password}>
          {login.isPending ? 'Entrando…' : 'Entrar'}
        </Button>
      </form>
      <p className={styles.hint}>
        <span className={styles.hintIcon} aria-hidden="true">
          <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
            <rect x="3" y="5" width="18" height="14" rx="2" />
            <path d="m3 7 9 6 9-6" />
          </svg>
        </span>
        Recebeu um convite? Abra o link do e-mail pra criar sua senha.
      </p>
    </AuthLayout>
  )
}
