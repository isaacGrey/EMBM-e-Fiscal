import { ApiError } from './account-api'

const maxPixels = 1600
const maxBytes = 64 * 1024
export const logoUploadLimit = 'PNG up to 1,600 × 1,600 px and 64 KiB.'
export const invoiceLogoSize = 'The Sales Invoice fits the logo within 14.1 × 12.7 mm and preserves its proportions.'

export async function readCompanyLogo(file: File) {
  if (file.type !== 'image/png' || file.size < 33 || file.size > maxBytes)
    throw new ApiError(400, logoUploadLimit)
  const header = new DataView(await file.slice(0, 24).arrayBuffer())
  if (header.getUint32(0) !== 0x89504e47 || header.getUint32(4) !== 0x0d0a1a0a || header.getUint32(12) !== 0x49484452)
    throw new ApiError(400, 'Choose a valid PNG logo.')
  const width = header.getUint32(16)
  const height = header.getUint32(20)
  if (!width || !height || width > maxPixels || height > maxPixels)
    throw new ApiError(400, `This logo is ${width} × ${height} px. Each side must fit within 1,600 px.`)
  const dataUrl = await new Promise<string>((resolve, reject) => {
    const reader = new FileReader()
    const failed = () => reject(new ApiError(400, 'The logo could not be read. Choose the file again.'))
    reader.onload = () => typeof reader.result === 'string' ? resolve(reader.result) : failed()
    reader.onerror = failed
    reader.readAsDataURL(file)
  })
  return { width, height, dataUrl }
}
