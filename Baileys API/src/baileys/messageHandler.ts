import {
    isJidBroadcast,
    isJidGroup,
    isJidNewsletter,
    isJidStatusBroadcast,
    isLidUser,
    isPnUser,
    jidDecode,
    normalizeMessageContent,
    type WAMessage,
    type WASocket,
} from '@whiskeysockets/baileys'
import { config } from '../config.js'
import { askAi } from '../services/aiClient.js'
import { logger } from '../utils/logger.js'

const log = logger.child({ module: 'inbound' })

// WhatsApp clears the "typing..." indicator after a while, so refresh it during long AI calls.
const TYPING_REFRESH_MS = 10_000

/**
 * Per-chat promise chains, so that when a user sends several messages in a row the
 * replies go out in the same order instead of racing each other.
 */
const chatQueues = new Map<string, Promise<void>>()

/**
 * Entry point for every real-time incoming message. Never throws: all failures are
 * logged and, where possible, answered with a fallback message.
 */
export async function handleIncomingMessage(sock: WASocket, msg: WAMessage): Promise<void> {
    const remoteJid = msg.key.remoteJid
    if (!remoteJid || !shouldHandle(msg, remoteJid)) return

    const text = extractText(msg)
    if (!text) return

    const previous = chatQueues.get(remoteJid) ?? Promise.resolve()
    const current = previous.then(() => processMessage(sock, msg, remoteJid, text))
    chatQueues.set(remoteJid, current)
    await current
    // Drop the entry once this chat's queue has drained, so the map doesn't grow forever.
    if (chatQueues.get(remoteJid) === current) chatQueues.delete(remoteJid)
}

function shouldHandle(msg: WAMessage, remoteJid: string): boolean {
    if (msg.key.fromMe) return false
    if (isJidStatusBroadcast(remoteJid) || isJidBroadcast(remoteJid) || isJidNewsletter(remoteJid)) return false
    if (config.ignoreGroups && isJidGroup(remoteJid)) return false
    // Protocol messages (revokes, edits, key distribution, ...) and reactions carry no user text.
    const content = normalizeMessageContent(msg.message)
    if (!content || content.protocolMessage || content.reactionMessage) return false
    return true
}

/** Pulls user-typed text out of a message, unwrapping ephemeral / view-once containers. */
function extractText(msg: WAMessage): string | null {
    const content = normalizeMessageContent(msg.message)
    if (!content) return null
    const text =
        content.conversation ||
        content.extendedTextMessage?.text ||
        content.imageMessage?.caption ||
        content.videoMessage?.caption ||
        content.documentMessage?.caption
    return text?.trim() || null
}

/**
 * Identifies who sent the message. The agent needs the sender's phone number: it is the
 * conversation key and the only thing used to request the user's data from the financial DB.
 *
 * WhatsApp increasingly addresses chats by LID (`...@lid`) instead of phone number, so:
 *  1. prefer a phone-number JID, either the chat/participant JID or its "alt" JID;
 *  2. otherwise ask Baileys' LID→phone mapping store;
 *  3. if the number is still unknown, fall back to the raw JID (the agent then answers without user data).
 */
async function resolveSender(sock: WASocket, msg: WAMessage, remoteJid: string): Promise<{ jid: string; phone: string | null }> {
    const candidates = (isJidGroup(remoteJid)
        ? [msg.key.participantAlt, msg.key.participant]
        : [msg.key.remoteJidAlt, remoteJid]
    ).filter((jid): jid is string => Boolean(jid))

    const pnJid = candidates.find((jid) => isPnUser(jid))
    if (pnJid) return { jid: pnJid, phone: phoneFromJid(pnJid) }

    const jid = candidates[0] ?? remoteJid
    if (isLidUser(jid)) {
        try {
            const mapped = await sock.signalRepository.lidMapping.getPNForLID(jid)
            if (mapped && isPnUser(mapped)) return { jid, phone: phoneFromJid(mapped) }
        } catch (err) {
            log.debug({ err, jid }, 'LID to phone lookup failed')
        }
    }
    return { jid, phone: null }
}

/** "5547999999999:12@s.whatsapp.net" -> "5547999999999" */
function phoneFromJid(jid: string): string | null {
    const user = jidDecode(jid)?.user
    return user && /^\d{8,15}$/.test(user) ? user : null
}

async function processMessage(sock: WASocket, msg: WAMessage, remoteJid: string, text: string): Promise<void> {
    const sender = await resolveSender(sock, msg, remoteJid)
    const ctx = { chat: remoteJid, sender: sender.jid, phone: sender.phone, messageId: msg.key.id }
    log.info(ctx, 'Incoming message')
    if (!sender.phone) log.warn(ctx, 'Sender phone number unknown; the agent will answer without the user\'s financial data')

    const stopTyping = await startTyping(sock, remoteJid, msg)
    let reply: string
    try {
        reply = await askAi({
            userId: sender.phone ?? sender.jid,
            message: text,
            senderName: msg.pushName ?? undefined,
            messageId: msg.key.id ?? undefined,
        })
    } catch (err) {
        log.error({ ...ctx, err }, 'AI API call failed, sending fallback message')
        reply = config.fallbackMessage
    } finally {
        await stopTyping()
    }

    try {
        await sock.sendMessage(remoteJid, { text: reply })
        log.info(ctx, 'Reply sent')
    } catch (err) {
        log.error({ ...ctx, err }, 'Failed to send reply')
    }
}

/** Shows "typing..." in the chat until the returned function is called. Best-effort only. */
async function startTyping(sock: WASocket, jid: string, msg: WAMessage): Promise<() => Promise<void>> {
    const send = (state: 'composing' | 'paused') =>
        sock.sendPresenceUpdate(state, jid).catch((err) => log.debug({ err, jid }, 'Presence update failed'))

    try {
        await sock.readMessages([msg.key]) // blue ticks
        await sock.presenceSubscribe(jid)
    } catch (err) {
        log.debug({ err, jid }, 'Read receipt / presence subscribe failed')
    }
    await send('composing')
    const timer = setInterval(() => void send('composing'), TYPING_REFRESH_MS)

    return async () => {
        clearInterval(timer)
        await send('paused')
    }
}
