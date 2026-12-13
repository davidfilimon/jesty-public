import { cp, mkdir, rm, writeFile } from 'node:fs/promises'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

const here = path.dirname(fileURLToPath(import.meta.url))
const source = path.resolve(here, '../../jesty-ui/dist')
const target = path.resolve(here, '../src-tauri/ui')

await rm(target, { recursive: true, force: true })
await mkdir(target, { recursive: true })
await cp(source, target, { recursive: true })
// Keep the placeholder so a fresh checkout still compiles before the UI is built.
await writeFile(path.join(target, '.gitkeep'), '')
console.log(`Copied the Jesty UI from ${source} to ${target}`)
