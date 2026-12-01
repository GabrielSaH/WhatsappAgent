import { mkdir, readdir, rm } from 'node:fs/promises'
import path from 'node:path'
import { useMultiFileAuthState } from '@whiskeysockets/baileys'
import { config } from '../config.js'
import { logger } from '../utils/logger.js'

const authPath = path.resolve(config.authDir)

/**
 * Loads (or creates) the multi-file auth state. The returned `saveCreds` must be
 * wired to the socket's `creds.update` event so key rotations are persisted.
 */
export async function loadAuthState() {
    await mkdir(authPath, { recursive: true })
    return useMultiFileAuthState(authPath)
}

/**
 * Wipes the stored session. Used after a logout, when the stored keys are no longer
 * valid and a fresh QR pairing is required.
 *
 * Only the directory's contents are removed, not the directory itself, because it
 * is usually a mounted Docker volume.
 */
export async function clearAuthState() {
    logger.warn({ authPath }, 'Clearing stored WhatsApp session')
    const entries = await readdir(authPath).catch(() => [] as string[])
    await Promise.all(entries.map((entry) => rm(path.join(authPath, entry), { recursive: true, force: true })))
}
