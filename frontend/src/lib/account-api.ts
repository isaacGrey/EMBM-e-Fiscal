export class ApiError extends Error {
  constructor(readonly status: number, message: string, readonly fields: Record<string, string[]> = {}) { super(message) }
}

async function readResponse<T>(response: Response): Promise<T> {
  if (!response.ok) {
    const problem = await response.json().catch(() => null)
    const title = typeof problem?.title === 'string' ? problem.title : ''
    throw new ApiError(response.status, title, problem?.errors ?? {})
  }
  if (response.status === 204) return undefined as T
  return response.json() as Promise<T>
}

async function accountRequest(path: string, method: string, payload?: unknown, apiRoot = '/api') {
  const headers: Record<string, string> = { Accept: 'application/json' }
  const multipart = payload instanceof FormData
  if (method !== 'GET') {
    const token = await fetch(apiRoot + '/auth/csrf', { headers, cache: 'no-store' }).then(readResponse<{ token: string }>)
    headers['X-EFiscal-CSRF'] = token.token
    if (!multipart && payload !== undefined) headers['Content-Type'] = 'application/json'
  }
  return fetch(apiRoot + path, { method, headers, cache: 'no-store',
    body: multipart ? payload : payload === undefined ? undefined : JSON.stringify(payload) })
}

export async function api<T = void>(path: string, method = 'GET', payload?: unknown): Promise<T> {
  return readResponse<T>(await accountRequest(path, method, payload))
}

export async function apiBlob(path: string, method: string, payload?: unknown, apiRoot?: string): Promise<Blob> {
  const response = await accountRequest(path, method, payload, apiRoot)
  if (!response.ok) await readResponse(response)
  return response.blob()
}

const requestMessages: Record<number, string> = {
  400: 'Check the information you entered and try again.',
  401: 'Your session may have ended. Sign in and try again.',
  403: 'You do not have access to do this. Ask your company administrator for help.',
  404: 'This record is unavailable. Return to the list and try again.',
  409: 'The information has changed. Open the latest version and try again.',
  413: 'This file is too large. Choose a smaller file and try again.',
  429: 'Too many attempts in a short time. Wait a moment and try again.',
}

function readableProblem(message: string) {
  return typeof message === 'string' && !!message.trim() && !/^(?:HTTP\b|[45]\d\d\b|RFC\b|Bad Request\.?$|Unauthorized\.?$|Forbidden\.?$|Not Found\.?$|Conflict\.?$|Too Many Requests\.?$|An error occurred\b|One or more validation errors\b|The request could not be completed\b)/i.test(message.trim())
}

export function errorMessage(error: unknown) {
  if (!(error instanceof ApiError))
    return 'Could not reach eFiscal. Check your connection and try again.'
  if (error.status >= 500)
    return 'eFiscal could not complete this request. Try again in a moment.'
  return Object.values(error.fields).flat().find(readableProblem)
    ?? (readableProblem(error.message) ? error.message : requestMessages[error.status])
    ?? 'Check the information you entered and try again.'
}

export type Session = {
  id: string; fullName: string; mobile: string; email: string
  kind: 'Customer' | 'Vendor' | 'Regulator'; status: string; pending: PendingSubscription | null
  vendor?: { development: boolean; regulatorAccessEnabled: boolean; permissions: string[] } | null
}
export type PendingSubscription = { planId: string; billing: 'monthly' | 'annual'; classification: 'b2b' | 'b2c'; status: 'PendingPayment' }

async function accountSession(apiRoot?: string) {
  try { return await readResponse<Session>(await accountRequest('/auth/me', 'GET', undefined, apiRoot)) }
  catch (error) {
    if (error instanceof ApiError && error.status === 401) return null
    throw error
  }
}

export function currentUser() {
  return accountSession()
}

// The API checks every protected request. A foreground refresh also clears an idle, replaced session.
const sessionRefresh = (query: { state: { data: Session | null | undefined } }) =>
  query.state.data ? 30_000 : false

export const sessionQuery = { queryKey: ['account-session'], queryFn: currentUser, retry: false,
  refetchInterval: sessionRefresh } as const

export async function birApi<T = void>(path: string, method = 'GET', payload?: unknown): Promise<T> {
  return readResponse<T>(await accountRequest(path, method, payload))
}

export function birApiBlob(path: string): Promise<Blob> {
  return apiBlob(path, 'GET')
}

export const birSessionQuery = {
  queryKey: ['bir-session'], queryFn: () => accountSession(), retry: false, refetchInterval: sessionRefresh,
} as const

export type Subscriber = { id: string; name: string; planId: string; billing: 'monthly' | 'annual' | 'manual'; status: string; roleId: string; companyLimit: number; userLimit: number; developmentFixture: boolean }
export type ActiveContext = { subscriberId: string; companyId: string; branchId: string | null }
export type WorkspaceData = { subscribers: Subscriber[]; active: ActiveContext | null; pending: PendingSubscription | null }
export type CompanyInput = { code: string; registeredName: string; tradeName: string; businessClassification: string; address: string; email: string; phone: string }
export type SubmittedCompanyProfile = {
  address: string; tin: string; vatStatus: string; rdoCode: string; registrationDetails: string; businessClassification: string; tradeName: string
  logo?: string | null
}
export type TaxpayerInput = { tin: string; vatStatus: string; rdoCode: string; effectiveFrom: string; registrationDetails: string; permitReference: string }
export type BranchInput = { type: string; code: string; name: string; address: string; taxRegistration: string; rdoCode: string; contact: string; requireClass: boolean }
export type Branch = Omit<BranchInput, 'rdoCode'> & { id: string }
export type CompanyList = { companies: { id: string; code: string; registeredName: string; hasBranches: boolean }[]; permissions: string[]; canAddCompany: boolean }
export type RdoReference = { code: string; name: string; developmentFixture: boolean }
export type RdoAssignment = { id: string; branchId: string | null; code: string; name: string; effectiveFrom: string; effectiveUntil: string | null; registrationStatus: string }
export type CompanyDetails = { company: CompanyInput & { logo: string | null }; taxpayer: Omit<TaxpayerInput, 'rdoCode' | 'effectiveFrom'> & { verificationStatus: string; issuanceStatus: string };
  configurationStatus: string; assignments: RdoAssignment[]; evidence: { id: string; name: string; uploadedAt: string }[] }
export type TeamData = { members: { userId: string; fullName: string; email: string; roleId: string; companyIds: string[] }[];
  invitations: { id: string; email: string; roleId: string; acceptedAt: string | null; expiresAt: string }[];
  roles: { id: string; name: string; permissions: string[] }[]; canManage: boolean }

export function manilaDate() {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Manila', year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts()
  return ['year', 'month', 'day'].map(type => parts.find(part => part.type === type)?.value).join('-')
}
export const manilaTimestamp = new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Manila' })

