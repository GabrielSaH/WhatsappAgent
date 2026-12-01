import makeWASocket, {
    Browsers,
    DEFAULT_CONNECTION_CONFIG,
    DisconnectReason,
    fetchLatestBaileysVersion,
    fetchLatestWaWebVersion,
    makeCacheableSignalKeyStore,
    type WASocket,
} from '@whiskeysockets/baileys'
import type { Boom } from '@hapi/boom'
import qrcode from 'qrcode-terminal'
import { clearAuthState, loadAuthState } from './auth.js'
import { handleIncomingMessage } from './messageHandler.js'
import { baileysLogger, logger } from '../utils/logger.js'
import { config } from '../config.js'

const log = logger.child({ module: 'whatsapp' })

const RECONNECT_BASE_DELAY_MS = 2_000
const RECONNECT_MAX_DELAY_MS = 60_000

export type ConnectionState = 'idle' | 'connecting' | 'qr' | 'open' | 'closed' | 'logged_out' | 'stopped'

export class WhatsAppNotReadyError extends Error {
    constructor() {
        super('WhatsApp connection is not ready')
        this.name = 'WhatsAppNotReadyError'
    }
}

export class RecipientNotOnWhatsAppError extends Error {
    constructor(readonly jid: string) {
        super(`${jid.split('@')[0]} is not registered on WhatsApp`)
        this.name = 'RecipientNotOnWhatsAppError'
    }
}

/**
 * Owns the Baileys socket for the lifetime of the process: creates it, re-creates it
 * after disconnects, and exposes a small API for the HTTP layer.
 */
class WhatsAppClient {
    private sock: WASocket | null = null
    private state: ConnectionState = 'idle'
    private reconnectAttempts = 0
    private reconnectTimer: NodeJS.Timeout | null = null
    private connecting = false

    get connectionState(): ConnectionState {
        return this.state
    }

    isReady(): boolean {
        return this.state === 'open' && this.sock !== null
    }

    async start(): Promise<void> {
        if (this.state === 'stopped') return
        await this.connect()
    }

    async stop(): Promise<void> {
        this.state = 'stopped'
        if (this.reconnectTimer) clearTimeout(this.reconnectTimer)
        // end() closes the websocket without logging out, so the session survives restarts.
        this.sock?.end(undefined)
        this.sock = null
    }

    /**
     * Sends a text message to a phone-number JID. The number is first checked against
     * WhatsApp, which also returns its canonical JID (this matters e.g. for Brazilian
     * mobile numbers registered with or without the extra leading 9).
     */
    async sendText(jid: string, text: string): Promise<{ jid: string; messageId: string | null | undefined }> {
        const sock = this.requireSocket()

        const [result] = (await sock.onWhatsApp(jid)) ?? []
        if (!result?.exists) {
            throw new RecipientNotOnWhatsAppError(jid)
        }

        const sent = await sock.sendMessage(result.jid, { text })
        return { jid: result.jid, messageId: sent?.key.id }
    }

    private requireSocket(): WASocket {
        if (!this.isReady() || !this.sock) throw new WhatsAppNotReadyError()
        return this.sock
    }

    private async connect(): Promise<void> {
        if (this.connecting || this.state === 'stopped') return
        this.connecting = true
        this.state = 'connecting'

        try {
            const { state: authState, saveCreds } = await loadAuthState()

            // Connecting with an outdated WA Web version gets rejected (405 "Connection Failure", no QR code),
            // so resolve the current one on every (re)connect.
            const { version, source } = await resolveWaVersion()
            log.info({ version: version.join('.'), source }, 'Connecting to WhatsApp')

            const sock = makeWASocket({
                version,
                auth: {
                    creds: authState.creds,
                    keys: makeCacheableSignalKeyStore(authState.keys, baileysLogger),
                },
                logger: baileysLogger,
                browser: Browsers.ubuntu('Chrome'),
                // Don't mark the account online on connect, so the phone keeps getting push notifications.
                markOnlineOnConnect: false,
                syncFullHistory: false,
                generateHighQualityLinkPreview: false,
            })
            this.sock = sock

            sock.ev.on('creds.update', saveCreds)

            sock.ev.on('connection.update', (update) => {
                const { connection, lastDisconnect, qr } = update

                if (qr) {
                    this.state = 'qr'
                    log.info('Scan the QR code below with WhatsApp (Settings > Linked devices > Link a device)')
                    qrcode.generate(qr, { small: true })
                }

                if (connection === 'open') {
                    this.state = 'open'
                    this.reconnectAttempts = 0
                    log.info({ user: sock.user?.id }, 'WhatsApp connection open')
                }

                if (connection === 'close') {
                    // Ignore close events from a socket we've already replaced.
                    if (this.sock !== sock) return
                    this.sock = null
                    void this.handleClose(lastDisconnect?.error)
                }
            })

            sock.ev.on('messages.upsert', ({ messages, type }) => {
                // 'append' is history/offline sync; only react to new, real-time messages.
                if (type !== 'notify') return
                for (const msg of messages) {
                    void handleIncomingMessage(sock, msg)
                }
            })
        } catch (err) {
            log.error({ err }, 'Failed to initialise WhatsApp socket')
            this.scheduleReconnect()
        } finally {
            this.connecting = false
        }
    }

    private async handleClose(error: Error | undefined): Promise<void> {
        if (this.state === 'stopped') return

        const statusCode = (error as Boom | undefined)?.output?.statusCode
        const reason = DisconnectReason[statusCode as DisconnectReason] ?? 'unknown'
        this.state = 'closed'

        switch (statusCode) {
            case DisconnectReason.loggedOut:
                // Session was revoked from the phone (or is otherwise invalid). The stored keys
                // are useless now, so wipe them and start over with a fresh QR code.
                this.state = 'logged_out'
                log.error(
                    { statusCode, reason },
                    'ALERT: WhatsApp session logged out. Stored credentials cleared, a new QR code must be scanned.',
                )
                await clearAuthState()
                this.reconnectAttempts = 0
                this.scheduleReconnect(0)
                return

            case DisconnectReason.connectionReplaced:
                // Another instance connected with the same session. Reconnecting would just
                // kick the other one off, leading to an endless tug-of-war.
                log.error({ statusCode, reason }, 'ALERT: Session opened elsewhere; not reconnecting. Restart the service to reclaim it.')
                return

            case DisconnectReason.forbidden:
                log.error({ statusCode, reason }, 'ALERT: WhatsApp refused the connection (account may be banned); not reconnecting.')
                return

            case DisconnectReason.restartRequired:
                // Expected right after pairing via QR code.
                log.info('WhatsApp requested a restart, reconnecting')
                this.scheduleReconnect(0)
                return

            case 405:
                // WhatsApp refuses the handshake, almost always because the WA Web version is outdated.
                // The version is resolved again on the next attempt.
                log.warn(
                    { statusCode },
                    'WhatsApp rejected the connection (405), usually an outdated WA Web version. Retrying with a freshly ' +
                        'resolved version; if it persists, set WA_VERSION (see .env.example).',
                )
                this.scheduleReconnect()
                return

            default:
                log.warn({ statusCode, reason, err: error }, 'WhatsApp connection closed, will reconnect')
                this.scheduleReconnect()
        }
    }

    private scheduleReconnect(delayMs?: number): void {
        if (this.state === 'stopped' || this.reconnectTimer) return

        const delay =
            delayMs ?? Math.min(RECONNECT_BASE_DELAY_MS * 2 ** this.reconnectAttempts, RECONNECT_MAX_DELAY_MS)
        this.reconnectAttempts++

        log.info({ delayMs: delay, attempt: this.reconnectAttempts }, 'Scheduling WhatsApp reconnect')
        this.reconnectTimer = setTimeout(() => {
            this.reconnectTimer = null
            void this.connect()
        }, delay)
    }
}

type WaVersion = [number, number, number]

/**
 * The WA Web version to announce. In order:
 *  1. WA_VERSION from the environment (manual override, e.g. "2.3000.1056670190");
 *  2. the version web.whatsapp.com currently serves (authoritative);
 *  3. the version in Baileys' GitHub source (can lag behind: it once returned the stale bundled
 *     version as "latest", which made every new pairing fail with 405 and no QR code);
 *  4. the version bundled with the installed Baileys.
 */
async function resolveWaVersion(): Promise<{ version: WaVersion; source: string }> {
    if (config.waVersion) return { version: config.waVersion, source: 'WA_VERSION' }

    const web = await fetchLatestWaWebVersion({}).catch((err) => ({ isLatest: false, version: undefined, error: err }))
    if (web.isLatest && web.version) return { version: web.version as WaVersion, source: 'web.whatsapp.com' }
    log.warn({ err: web.error }, 'Could not read the WA Web version from web.whatsapp.com')

    const github = await fetchLatestBaileysVersion().catch((err) => ({ isLatest: false, version: undefined, error: err }))
    if (github.isLatest && github.version) return { version: github.version as WaVersion, source: 'baileys-github' }

    log.warn('Could not fetch the latest WA Web version; using the one bundled with Baileys (may be rejected with 405)')
    return { version: DEFAULT_CONNECTION_CONFIG.version as WaVersion, source: 'bundled' }
}

export const whatsapp = new WhatsAppClient()
