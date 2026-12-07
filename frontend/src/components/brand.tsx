import { Link } from 'react-router-dom'

export const productName = 'EMBM EFiscal powered by AccountingSuite'

export function Brand({ home = true }: { home?: boolean }) {
  const identity = <><img src="/mark.svg" alt="" width="34" height="34" /><span className="brand-name">
    <strong>EMBM EFiscal</strong><small>powered by AccountingSuite</small>
  </span></>
  return home ? <Link to="/" className="brand" aria-label={productName + ' home'}>{identity}</Link>
    : <span className="brand" aria-label={productName}>{identity}</span>
}
