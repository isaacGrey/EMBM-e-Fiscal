import { useEffect, useRef, useState } from 'react'
import { getDocument, GlobalWorkerOptions, type PDFDocumentProxy, type RenderTask } from 'pdfjs-dist'
import workerUrl from 'pdfjs-dist/build/pdf.worker.min.mjs?url'
import { Button, ErrorState, LoadingState } from '@/components/ui'

GlobalWorkerOptions.workerSrc = workerUrl

export default function DocumentPdfPreview({ url }: { url: string }) {
  const [pdf, setPdf] = useState<PDFDocumentProxy>()
  const [page, setPage] = useState(1)
  const [renderedPage, setRenderedPage] = useState(0)
  const [failed, setFailed] = useState(false)
  const canvas = useRef<HTMLCanvasElement>(null)

  useEffect(() => {
    const task = getDocument({ url })
    let current = true
    void task.promise.then(
      document => { if (current) setPdf(document) },
      () => { if (current) setFailed(true) },
    )
    return () => {
      current = false
      void task.destroy().catch(() => undefined)
    }
  }, [url])

  useEffect(() => {
    const target = canvas.current
    if (!pdf || !target) return
    let current = true
    let render: RenderTask | undefined
    void (async () => {
      try {
        const sheet = await pdf.getPage(page)
        if (!current) return
        const viewport = sheet.getViewport({ scale: 2 })
        target.width = Math.ceil(viewport.width)
        target.height = Math.ceil(viewport.height)
        render = sheet.render({ canvas: target, viewport })
        await render.promise
        if (current) setRenderedPage(page)
      } catch {
        if (current) setFailed(true)
      }
    })()
    return () => {
      current = false
      render?.cancel()
    }
  }, [page, pdf])

  const visible = renderedPage === page && !failed
  return <>
    <div className="doc-actions">
      {pdf && pdf.numPages > 1 && <>
        <Button type="button" variant="light" disabled={!visible || page === 1} onClick={() => setPage(page - 1)}>Previous PDF page</Button>
        <span>Page {page} of {pdf.numPages}</span>
        <Button type="button" variant="light" disabled={!visible || page === pdf.numPages} onClick={() => setPage(page + 1)}>Next PDF page</Button>
      </>}
      <a className="text-link" href={url} target="_blank" rel="noreferrer">Open preview in a new tab</a>
    </div>
    {failed ? <ErrorState>Could not display the preview here. Open the PDF in a new tab or download it to review the complete document.</ErrorState> :
      !visible && <LoadingState label="Rendering PDF preview…" />}
    <canvas ref={canvas} className="doc-preview-page" role="img" aria-label={'Document PDF preview page ' + page} hidden={!visible} />
  </>
}
