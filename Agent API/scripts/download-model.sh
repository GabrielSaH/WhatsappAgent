#!/usr/bin/env bash
# Downloads the default local LLM (GGUF format) into ./models.
#
# Default: Qwen3-4B-Instruct-2507, quantized Q4_K_M (~2.5 GB, Apache-2.0 license).
# Why this one: good Portuguese, follows system prompts well, non-"thinking" variant
# (answers directly, no hidden reasoning tokens = faster on CPU), fits easily in 16 GB RAM.
#
# Usage:
#   ./scripts/download-model.sh            # default model
#   ./scripts/download-model.sh small      # Qwen2.5-3B-Instruct Q4_K_M (~2.1 GB, faster, weaker)
set -euo pipefail

cd "$(dirname "$0")/.."
mkdir -p models

case "${1:-default}" in
  default)
    URL="https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF/resolve/main/Qwen3-4B-Instruct-2507-Q4_K_M.gguf"
    FILE="models/Qwen3-4B-Instruct-2507-Q4_K_M.gguf" ;;
  small)
    URL="https://huggingface.co/Qwen/Qwen2.5-3B-Instruct-GGUF/resolve/main/qwen2.5-3b-instruct-q4_k_m.gguf"
    FILE="models/qwen2.5-3b-instruct-q4_k_m.gguf" ;;
  *) echo "unknown model '$1' (use: default | small)"; exit 1 ;;
esac

if [[ -f "$FILE" ]]; then
  echo "Already present: $FILE"; exit 0
fi

echo "Downloading $URL"
# -C - resumes a partial download if the script is re-run.
curl -L --fail -C - -o "$FILE.part" "$URL"
mv "$FILE.part" "$FILE"
echo "Saved to $FILE"
