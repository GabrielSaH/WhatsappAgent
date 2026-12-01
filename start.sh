#!/usr/bin/env bash
# Starts the WhatsApp gateway and the FinanceAgent API together (configured from .env).
cd "$(dirname "$0")" && exec node scripts/start.mjs "$@"
