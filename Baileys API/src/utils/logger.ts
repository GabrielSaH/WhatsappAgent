import pino from 'pino'
import { config } from '../config.js'

export const logger = pino({
    level: config.logLevel,
    base: { service: 'whatsapp-gateway' },
    timestamp: pino.stdTimeFunctions.isoTime,
})

/** Baileys is very chatty; give it its own child logger with a quieter default level. */
export const baileysLogger = logger.child({ module: 'baileys' }, { level: process.env.BAILEYS_LOG_LEVEL || 'warn' })
