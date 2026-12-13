import { StrictMode, useEffect, lazy, Suspense } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter, Link, Navigate, Route, Routes, useLocation } from 'react-router-dom'
import { QueryClient, QueryClientProvider, useQuery } from '@tanstack/react-query'
import '@fontsource-variable/inter'
import '@fontsource-variable/plus-jakarta-sans'
import './styles.css'
import './public-pages.css'
import { Home } from '@/pages/home'
import { PublicLayout } from '@/components/public-layout'
import { LoadingState } from '@/components/ui'
import { catalogQuery } from '@/lib/subscriptions'

const GetStarted = lazy(() => import('@/pages/registration').then(module => ({ default: module.GetStarted })))
const Pricing = lazy(() => import('@/pages/pricing').then(module => ({ default: module.Pricing })))
const ConnectionRequest = lazy(() => import('@/pages/connection-request').then(module => ({ default: module.ConnectionRequest })))
const Features = lazy(() => import('@/pages/public-pages').then(module => ({ default: module.Features })))
const Integrations = lazy(() => import('@/pages/public-pages').then(module => ({ default: module.Integrations })))
const HowItWorks = lazy(() => import('@/pages/public-pages').then(module => ({ default: module.HowItWorks })))
const Faq = lazy(() => import('@/pages/public-pages').then(module => ({ default: module.Faq })))
const Resources = lazy(() => import('@/pages/public-pages').then(module => ({ default: module.Resources })))
const Contact = lazy(() => import('@/pages/public-pages').then(module => ({ default: module.Contact })))
const SignIn = lazy(() => import('@/pages/identity').then(module => ({ default: module.IdentitySignIn })))
const RecoverAccount = lazy(() => import('@/pages/identity').then(module => ({ default: module.RecoverAccount })))
const VerifyEmail = lazy(() => import('@/pages/identity').then(module => ({ default: module.VerifyEmail })))
const ConfirmOnboardingEmail = lazy(() => import('@/pages/identity').then(module => ({ default: module.ConfirmOnboardingEmail })))
const ResetPassword = lazy(() => import('@/pages/identity').then(module => ({ default: module.ResetPassword })))
const Invitation = lazy(() => import('@/pages/identity').then(module => ({ default: module.Invitation })))
const VendorWorkspace = lazy(() => import('@/pages/vendor-workspace').then(module => ({ default: module.VendorWorkspace })))
const ClientWorkspace = lazy(() => import('@/pages/workspace').then(module => ({ default: module.ClientWorkspace })))
const BirSignIn = lazy(() => import('@/pages/portals').then(module => ({ default: module.BirSignIn })))
const BirWorkspace = lazy(() => import('@/pages/regulator').then(module => ({ default: module.BirWorkspace })))
const PortalLayout = lazy(() => import('@/pages/portals').then(module => ({ default: module.PortalLayout })))
const queryClient = new QueryClient()

function LegacyPurchase({ registration = false }: { registration?: boolean }) {
  const catalog = useQuery(catalogQuery)
  if (catalog.isPending) return <main id="main-content" className="container section"><LoadingState /></main>
  if (!catalog.data?.checkoutAvailable) return <Navigate to="/request-connection" replace />
  return registration ? <GetStarted /> : <Pricing />
}

function ScrollToRoute() {
  const { pathname, hash } = useLocation()
  useEffect(() => {
    if (hash) {
      document.getElementById(hash.slice(1))?.scrollIntoView()
    } else {
      window.scrollTo(0, 0)
    }
  }, [pathname, hash])
  return null
}

function App() {
  return <><a className="skip-link" href="#main-content" onClick={event => {
    const main = document.getElementById('main-content')
    if (!main) return
    event.preventDefault()
    main.tabIndex = -1
    main.focus()
  }}>Skip to content</a>
    <Suspense fallback={<div className="container section"><LoadingState /></div>}>
      <ScrollToRoute />
      <Routes>
        <Route element={<PublicLayout />}>
          <Route path="/" element={<Home />} />
          <Route path="/features" element={<Features />} />
          <Route path="/integrations" element={<Integrations />} />
          <Route path="/how-it-works" element={<HowItWorks />} />
          <Route path="/pricing" element={<LegacyPurchase />} />
          <Route path="/faq" element={<Faq />} />
          <Route path="/resources" element={<Resources />} />
          <Route path="/contact" element={<Contact />} />
          <Route path="/get-started" element={<LegacyPurchase registration />} />
          <Route path="/request-connection" element={<ConnectionRequest />} />
        </Route>
        <Route path="/sign-in" element={<SignIn kind="client" />} />
        <Route path="/vendor/sign-in" element={<SignIn kind="vendor" />} />
        <Route path="/bir/sign-in" element={<BirSignIn />} />
        <Route path="/forgot-password" element={<RecoverAccount />} />
        <Route path="/resend-verification" element={<RecoverAccount resend />} />
        <Route path="/verify-email" element={<VerifyEmail />} />
        <Route path="/onboarding/confirm" element={<ConfirmOnboardingEmail />} />
        <Route path="/reset-password" element={<ResetPassword />} />
        <Route path="/invitation" element={<Invitation />} />
        <Route path="/portal/client/*" element={<ClientWorkspace />} />
        <Route path="/preview/client" element={<PortalLayout role="client" />} />
        <Route path="/portal/vendor" element={<VendorWorkspace />} />
        {['subscribers', 'connection-requests', 'companies', 'client-users', 'subscriptions', 'credits', 'bir-access', 'fiscal-defaults', 'system', 'security', 'platform', 'official-email'].map(section =>
          <Route key={section} path={'/portal/vendor/' + section} element={<VendorWorkspace />} />)}
        <Route path="/portal/vendor/access" element={<VendorWorkspace />} />
        <Route path="/portal/vendor/bir-connector" element={<VendorWorkspace />} />
        <Route path="/portal/vendor/taxpayer-review" element={<VendorWorkspace />} />
        <Route path="/portal/vendor/accreditation" element={<VendorWorkspace />} />
        <Route path="/portal/vendor/regulatory-schemas" element={<VendorWorkspace />} />
        <Route path="/portal/vendor/connectors" element={<VendorWorkspace />} />
        <Route path="/portal/vendor/connectors/:connectorId" element={<VendorWorkspace />} />
        <Route path="/portal/bir" element={<BirWorkspace />} />
        <Route path="*" element={<main className="container section" id="main-content"><h1>Page not found</h1><Link className="text-link" to="/">Back to EMBM EFiscal</Link></main>} />
      </Routes>
    </Suspense>
  </>
}

createRoot(document.getElementById('root')!).render(<StrictMode><QueryClientProvider client={queryClient}><BrowserRouter><App /></BrowserRouter></QueryClientProvider></StrictMode>)
