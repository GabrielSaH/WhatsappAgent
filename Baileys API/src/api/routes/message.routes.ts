import { setTimeout as sleep } from 'node:timers/promises'
import { Router, type Response } from 'express'
import { config } from '../../config.js'
import { RecipientNotOnWhatsAppError, WhatsAppNotReadyError, whatsapp } from '../../baileys/client.js'
import { toJid } from '../../utils/validator.js'
import { logger } from '../../utils/logger.js'

const log = logger.child({ module: 'outbound' })

// WhatsApp's own limit is ~65k characters; keep a comfortable margin.
const MAX_MESSAGE_LENGTH = 4096

export const messageRouter = Router()

function badRequest(res: Response, error: string) {
    res.status(400).json({ success: false, error })
}

function validateMessage(message: unknown): string | null {
    if (typeof message !== 'string' || !message.trim()) return '"message" is required and must be a non-empty string'
    if (message.length > MAX_MESSAGE_LENGTH) return `"message" must be at most ${MAX_MESSAGE_LENGTH} characters`
    return null
}

/**
 * POST /api/messages/send
 * Body: { "phone": "5547999999999", "message": "Hello" }
 */
messageRouter.post('/send', async (req, res) => {
    const { phone, message } = req.body ?? {}

    if (phone === undefined || phone === null || phone === '') return badRequest(res, '"phone" is required')
    const messageError = validateMessage(message)
    if (messageError) return badRequest(res, messageError)

    const jid = toJid(phone)
    if (!jid) return badRequest(res, '"phone" must be a valid number with country code, e.g. 5547999999999')

    if (!whatsapp.isReady()) {
        res.status(503).json({ success: false, error: 'WhatsApp is not connected', state: whatsapp.connectionState })
        return
    }

    try {
        const result = await whatsapp.sendText(jid, message)
        log.info({ jid: result.jid, messageId: result.messageId }, 'Outbound message sent')
        res.json({ success: true, messageId: result.messageId, jid: result.jid })
    } catch (err) {
        if (err instanceof WhatsAppNotReadyError) {
            res.status(503).json({ success: false, error: err.message, state: whatsapp.connectionState })
        } else if (err instanceof RecipientNotOnWhatsAppError) {
            res.status(404).json({ success: false, error: err.message })
        } else {
            log.error({ err, jid }, 'Outbound send failed')
            res.status(502).json({ success: false, error: 'Failed to send message via WhatsApp' })
        }
    }
})

/**
 * POST /api/messages/broadcast
 * Body: { "phones": ["5547999999999", ...], "message": "Hello" }
 *
 * Sends sequentially with a delay between recipients: blasting many messages at once is
 * the quickest way to get a WhatsApp number banned. Returns per-recipient results.
 */
messageRouter.post('/broadcast', async (req, res) => {
    const { phones, message } = req.body ?? {}

    if (!Array.isArray(phones) || phones.length === 0) return badRequest(res, '"phones" must be a non-empty array')
    if (phones.length > config.broadcastMaxRecipients) {
        return badRequest(res, `"phones" may contain at most ${config.broadcastMaxRecipients} numbers`)
    }
    const messageError = validateMessage(message)
    if (messageError) return badRequest(res, messageError)

    const invalid = phones.filter((p) => !toJid(p))
    if (invalid.length > 0) {
        res.status(400).json({ success: false, error: 'Some phone numbers are invalid', invalid })
        return
    }

    if (!whatsapp.isReady()) {
        res.status(503).json({ success: false, error: 'WhatsApp is not connected', state: whatsapp.connectionState })
        return
    }

    const jids = [...new Set(phones.map((p) => toJid(p)!))]
    const results: Array<{ phone: string; success: boolean; messageId?: string | null; error?: string }> = []

    for (const [i, jid] of jids.entries()) {
        const phone = jid.split('@')[0]!
        try {
            const result = await whatsapp.sendText(jid, message)
            results.push({ phone, success: true, messageId: result.messageId })
        } catch (err) {
            if (err instanceof WhatsAppNotReadyError) {
                // Connection dropped mid-broadcast: mark the rest as not attempted.
                for (const rest of jids.slice(i)) {
                    results.push({ phone: rest.split('@')[0]!, success: false, error: 'WhatsApp disconnected' })
                }
                break
            }
            const error = err instanceof RecipientNotOnWhatsAppError ? 'Not on WhatsApp' : 'Send failed'
            if (!(err instanceof RecipientNotOnWhatsAppError)) log.error({ err, jid }, 'Broadcast send failed')
            results.push({ phone, success: false, error })
        }
        if (i < jids.length - 1) await sleep(config.broadcastDelayMs)
    }

    const sent = results.filter((r) => r.success).length
    log.info({ total: results.length, sent }, 'Broadcast finished')
    res.json({ success: sent === results.length, sent, failed: results.length - sent, results })
})
