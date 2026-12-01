@echo off
rem Starts the WhatsApp gateway and the FinanceAgent API together (configured from .env).
cd /d "%~dp0"
node scripts\start.mjs %*
