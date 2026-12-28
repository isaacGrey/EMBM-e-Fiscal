export function PageLoading({ label = 'Loading eFiscal…' }: { label?: string }) {
  return <main id="main-content" className="page-loading">
    <div className="page-loading-status" role="status">
      <span className="page-loading-mark" aria-hidden="true">
        <img src="/efiscal-logo.png" alt="" width={82} height={82} />
      </span>
      <span className="page-loading-name">EMBM EFiscal</span>
      <span className="page-loading-label">{label}</span>
    </div>
  </main>
}
