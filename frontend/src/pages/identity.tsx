import { useState, type FormEvent, type ReactNode } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, ArrowRight, LockKeyhole } from 'lucide-react'
import { Link, Navigate, useLocation, useNavigate, useSearchParams } from 'react-router-dom'
import { Brand } from '@/components/brand'
import { PageLoading } from '@/components/page-loading'
import { PasswordInput } from '@/components/password-input'
import { Button, Card, ErrorState, Field, Input, LoadingState } from '@/components/ui'
import { api, errorMessage, sessionQuery } from '@/lib/account-api'

export function AccountShell({ title, description, children, wide }: { title: string; description: string; children: ReactNode; wide?: boolean }) {
  return <main className="access-page" id="main-content"><div className={wide ? 'access-wrap vendor-billing-wrap' : 'access-wrap sign-in-wrap'}>
    <Brand /><Link className="back-link" to="/"><ArrowLeft size={16} /> Back to EMBM EFiscal</Link>
    <Card className="sign-in-card"><span className="icon-tile"><LockKeyhole size={22} /></span><h1>{title}</h1><p>{description}</p>{children}</Card>
  </div></main>
}

function useAccountAction() {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [done, setDone] = useState(false)
  async function run(action: () => Promise<unknown>) {
    setBusy(true)
    setError('')
    try { await action(); setDone(true) }
    catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }
  return { busy, error, done, run }
}

function useEmailToken() {
  const { hash } = useLocation()
  return new URLSearchParams(hash.replace(/^#/, '')).get('token') ?? ''
}

export function IdentitySignIn({ kind }: { kind: 'client' | 'vendor' }) {
  const vendor = kind === 'vendor'
  const action = useAccountAction()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const session = useQuery({ ...sessionQuery, enabled: !vendor })
  const [params] = useSearchParams()
  const token = useEmailToken()
  const next = params.get('return')
  const destination = vendor ? '/portal/admin' : (next === 'invitation' || next === 'owner-invitation') && token
    ? '/invitation' + (next === 'owner-invitation' ? '?setup=owner' : '') + '#token=' + encodeURIComponent(token) : '/portal/client'
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    void action.run(async () => {
      await api('/auth/' + (vendor ? 'vendor/' : '') + 'login', 'POST', {
        email: form.get('email'), password: form.get('password'), rememberMe: form.has('remember'),
        ...(vendor ? { mfaCode: form.get('mfaCode') } : {}),
      })
      queryClient.clear()
      navigate(destination, { replace: true })
    })
  }
  if (!vendor && (session.isPending || (session.isFetching && !session.isFetchedAfterMount)))
    return <PageLoading label="Checking your session…" />
  if (!vendor && !session.isError && session.data?.kind === 'Customer') return <Navigate to={destination} replace />
  return <AccountShell title={vendor ? 'Super Admin Portal' : 'Client Business Portal'}
    description={vendor ? 'For authorized administrators. Production access requires multi-factor authentication.' : 'Sign in to your EMBM EFiscal account.'}>
    <form onSubmit={submit}><fieldset disabled={action.busy}>
      <Field id="sign-in-email" label={vendor ? 'Administrator email' : 'Email address'}><Input id="sign-in-email" name="email" type="email" maxLength={254} autoComplete="username" required /></Field>
      <Field id="sign-in-password" label="Password"><PasswordInput id="sign-in-password" name="password" nameForToggle="password" autoComplete="current-password" maxLength={128} required /></Field>
      {vendor && <Field id="sign-in-mfa" label="Authenticator code"><Input id="sign-in-mfa" name="mfaCode" inputMode="numeric" autoComplete="one-time-code" maxLength={6} /></Field>}
      {!vendor && <div>
        <label className="acknowledgement"><input type="checkbox" name="remember" aria-describedby="remember-session-note" /> Remember Me</label>
        <small id="remember-session-note">Stay signed in on this browser for up to 7 days.</small>
      </div>}
      {action.error && <ErrorState>{action.error}</ErrorState>}
      <Button type="submit">{action.busy ? 'Signing in…' : 'Sign In'} <ArrowRight size={16} /></Button>
    </fieldset></form>
    {!vendor && <div className="identity-links">
      <Link className="text-link" to="/forgot-password">Forgot Password</Link>
      <Link className="text-link" to="/request-connection">Request a connection</Link>
    </div>}
  </AccountShell>
}

export function RecoverAccount({ resend = false }: { resend?: boolean }) {
  const action = useAccountAction()
  const [params] = useSearchParams()
  const { hash } = useLocation()
  const navigate = useNavigate()
  const [requestedEmail, setEmail] = useState('')
  const addressFromLink = new URLSearchParams(hash.slice(1)).get('email') ?? ''
  const validLink = !resend && addressFromLink.length <= 254 && /^[^@\s]+@[^@\s]+$/.test(addressFromLink)
  const email = validLink ? addressFromLink : requestedEmail
  const [grant, setGrant] = useState('')
  function changeEmail() {
    setEmail('')
    if (hash) navigate('/forgot-password', { replace: true })
  }
  if (grant) return <ResetPasswordForm token={grant} />
  if (email) return <VerifyRecoveryCode email={email} verified={setGrant} changeEmail={changeEmail} />
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const address = String(form.get('email')).trim()
    void action.run(async () => {
      await api(resend ? '/auth/resend-verification' : '/auth/forgot-password', 'POST', { email: address })
      if (!resend) setEmail(address)
    })
  }
  return <AccountShell title={resend ? 'Resend verification' : 'Forgot Password'}
    description={resend ? 'Request another link to verify your email.' : 'Enter your registered email address to receive a verification code.'}>
    {action.done && resend ? <p className="identity-result" role="status">If eligible, an email will arrive shortly.{import.meta.env.DEV && ' Local development uses the simulated mailbox.'}</p>
      : <form onSubmit={submit}><fieldset disabled={action.busy}>
        <Field id="recovery-email" label="Email address"><Input id="recovery-email" name="email" type="email" maxLength={254} required autoComplete="email" defaultValue={params.get('email') ?? ''} /></Field>
        {action.error && <ErrorState>{action.error}</ErrorState>}
        <Button type="submit">{action.busy ? 'Sending…' : 'Send email'}</Button>
      </fieldset></form>}
    <Link className="text-link section-link" to="/sign-in">Back to Sign In</Link>
  </AccountShell>
}

function VerifyRecoveryCode({ email, verified, changeEmail }: { email: string; verified: (token: string) => void; changeEmail: () => void }) {
  const action = useAccountAction()
  const resend = useAccountAction()
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const code = new FormData(event.currentTarget).get('code')
    void action.run(async () => {
      const result = await api<{ token: string }>('/auth/verify-reset-code', 'POST', { email, code })
      verified(result.token)
    })
  }
  return <AccountShell title="Verify your email" description="Enter the 8-digit code below within 10 minutes.">
    <p role="status">Only registered, verified accounts receive a code. Check the inbox and spam folder for <strong>{email}</strong>.</p>
    <Button type="button" disabled={action.busy || resend.busy} onClick={changeEmail}>Change email address</Button>
    <form onSubmit={submit}><fieldset disabled={action.busy || resend.busy}>
      <Field id="reset-code" label="Verification code">
        <Input id="reset-code" name="code" inputMode="numeric" autoComplete="one-time-code" pattern="[0-9]{8}" maxLength={8} required />
      </Field>
      {(action.error || resend.error) && <ErrorState>{action.error || resend.error}</ErrorState>}
      <Button type="submit">{action.busy ? 'Verifying...' : 'Verify code'}</Button>
      <Button type="button" onClick={() => void resend.run(() => api('/auth/forgot-password', 'POST', { email }))}>Resend code</Button>
      {resend.done && <p role="status">Allow one minute between requests. Use the latest code.</p>}
    </fieldset></form>
    <Link className="text-link section-link" to="/sign-in">Back to Sign In</Link>
  </AccountShell>
}

export function VerifyEmail() {
  const token = useEmailToken()
  const action = useAccountAction()
  return <AccountShell title={action.done ? 'Email verified' : 'Verify your email'}
    description={action.done ? 'Sign in to view your subscription and payment status.' : 'Confirm your email address to continue with your subscription.'}>
    {action.done ? <Button type="button" asChild className="section-link"><Link to="/sign-in">Sign In</Link></Button>
      : <div className="identity-links">
        {(!token || action.error) && <ErrorState>{action.error || 'This link is invalid or expired.'}</ErrorState>}
        {token && <Button type="button" disabled={action.busy} onClick={() => void action.run(() => api('/auth/verify-email', 'POST', { token }))}>
          {action.busy ? 'Verifying…' : 'Verify email'}
        </Button>}
        <Link className="text-link" to="/resend-verification">Request another verification link</Link>
      </div>}
  </AccountShell>
}

export function ResetPassword() {
  return <ResetPasswordForm token={useEmailToken()} />
}

function ResetPasswordForm({ token }: { token: string }) {
  const action = useAccountAction()
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    void action.run(() => api('/auth/reset-password', 'POST', { token, password: form.get('password'), confirmation: form.get('confirmation') }))
  }
  return <AccountShell title={action.done ? 'Password reset' : 'Reset Password'}
    description={action.done ? 'Your previous sessions have ended. Sign in with your new password.' : 'Use 12 to 128 characters and confirm your new password.'}>
    {action.done ? <Link className="text-link section-link" to="/sign-in">Sign In</Link> : <>
      {!token && <ErrorState>This link is invalid or expired.</ErrorState>}
      {token && <form onSubmit={submit}><fieldset disabled={action.busy}>
        <NewPasswordFields prefix="reset" />
        {action.error && <ErrorState>{action.error}</ErrorState>}
        <Button type="submit">{action.busy ? 'Resetting…' : 'Reset password'}</Button>
      </fieldset></form>}
      <Link className="text-link section-link" to="/forgot-password">Request a new code</Link>
    </>}
  </AccountShell>
}

export function NewPasswordFields({ prefix }: { prefix: string }) {
  return <>
    <Field id={prefix + '-password'} label="New password"><PasswordInput id={prefix + '-password'} name="password" nameForToggle="new password" minLength={12} maxLength={128} autoComplete="new-password" required /></Field>
    <Field id={prefix + '-confirmation'} label="Confirm new password"><PasswordInput id={prefix + '-confirmation'} name="confirmation" nameForToggle="password confirmation" minLength={12} maxLength={128} autoComplete="new-password" required /></Field>
  </>
}

export function ConfirmOnboardingEmail() {
  const request = useEmailToken()
  const action = useAccountAction()
  return <AccountShell title={action.done ? 'Onboarding email confirmed' : 'Confirm your onboarding email'}
    description={action.done ? 'EMBM will send your private activation link and company activation code when your company is ready.'
      : 'Enter the one-time code from your approval email.'}>
    {!request && <ErrorState>Open the link from your onboarding approval email.</ErrorState>}
    {action.error && <ErrorState>{action.error}</ErrorState>}
    {!action.done && request && <form onSubmit={event => {
      event.preventDefault()
      const form = new FormData(event.currentTarget)
      void action.run(() => api('/connection-requests/confirm-email', 'POST', { request, code: form.get('code') }))
    }}><fieldset disabled={action.busy}>
      <Field id="onboarding-confirmation-code" label="Email confirmation code">
        <Input id="onboarding-confirmation-code" name="code" inputMode="numeric" autoComplete="one-time-code" pattern="[0-9]{8}" maxLength={8} required />
      </Field>
      <Button type="submit">{action.busy ? 'Confirming…' : 'Confirm email'}</Button>
    </fieldset></form>}
  </AccountShell>
}

function CompanyActivationCode() {
  return <Field id="invite-activation" label="Company activation code">
    <Input id="invite-activation" name="activationCode" autoComplete="off" autoCapitalize="characters" spellCheck={false} maxLength={16}
      pattern="[0-9A-Fa-f]{16}" required />
  </Field>
}

export function Invitation() {
  const token = useEmailToken()
  const [params] = useSearchParams()
  const ownerSetup = params.get('setup') === 'owner'
  const action = useAccountAction()
  const user = useQuery(sessionQuery)
  const signedIn = user.data?.kind === 'Customer'
  function register(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    void action.run(() => api('/invitations/register', 'POST', {
      token, fullName: form.get('fullName'), mobile: form.get('mobile'), password: form.get('password'), confirmation: form.get('confirmation'),
      termsAccepted: form.has('terms'), privacyAccepted: form.has('privacy'), username: form.get('username'),
      activationCode: form.get('activationCode'), jobTitle: form.get('jobTitle'), officePhone: form.get('officePhone'),
    }))
  }
  return <AccountShell title={action.done ? 'Invitation accepted' : ownerSetup ? 'Activate your company account' : 'Join an eFiscal subscriber'}
    description={action.done ? 'Your company access is available from the Client Business Portal.' : ownerSetup
      ? 'Use the activation code from your private invitation and set up the account owner.'
      : 'Use the account for your invited email address, or create it here if you are new.'}>
    {!token && <ErrorState>This invitation is invalid or expired.</ErrorState>}
    {action.error && <ErrorState>{action.error}</ErrorState>}
    {user.isPending && <LoadingState />}
    {action.done ? <Link className="text-link section-link" to={signedIn ? '/portal/client' : '/sign-in'}>{signedIn ? 'Open Client Portal' : 'Sign In'}</Link>
      : token && signedIn ? <form onSubmit={event => {
        event.preventDefault()
        const form = new FormData(event.currentTarget)
        void action.run(() => api('/invitations/accept', 'POST', { token, activationCode: form.get('activationCode') }))
      }}><fieldset disabled={action.busy}>
        {ownerSetup && <CompanyActivationCode />}
        <Button type="submit">Accept invitation</Button>
      </fieldset></form>
      : token && !user.isPending && <>
        <Link className="text-link section-link" to={'/sign-in?return=' + (ownerSetup ? 'owner-invitation' : 'invitation') + '#token=' + encodeURIComponent(token)}>Sign In to accept</Link>
        <form onSubmit={register}><fieldset disabled={action.busy}>
          {ownerSetup && <><CompanyActivationCode />
            <Field id="invitation-username" label="Username (your invited email)"><Input id="invitation-username" name="username" type="email" autoComplete="username" maxLength={254} required /></Field>
          </>}
          <Field id="invitation-name" label="Full name"><Input id="invitation-name" name="fullName" autoComplete="name" maxLength={100} required /></Field>
          <Field id="invitation-mobile" label="Mobile number"><Input id="invitation-mobile" name="mobile" type="tel" autoComplete="tel" required maxLength={13} /></Field>
          {ownerSetup && <>
            <Field id="invitation-job-title" label="Job title (optional)"><Input id="invitation-job-title" name="jobTitle" autoComplete="organization-title" maxLength={100} /></Field>
            <Field id="invitation-office-phone" label="Office phone (optional)"><Input id="invitation-office-phone" name="officePhone" type="tel" maxLength={30} /></Field>
          </>}
          <NewPasswordFields prefix="invite" />
          <label className="acknowledgement"><input type="checkbox" name="terms" required /> I acknowledge the development terms.</label>
          <label className="acknowledgement"><input type="checkbox" name="privacy" required /> I acknowledge the development privacy notice.</label>
          <Button type="submit">{action.busy ? 'Creating…' : 'Create account and accept'}</Button>
        </fieldset></form>
      </>}
  </AccountShell>
}
