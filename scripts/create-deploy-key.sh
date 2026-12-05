#!/usr/bin/env bash
# Opretter et SSH-nøglepar til deployment af Pages-sitet.
# Brug: ./scripts/create-deploy-key.sh [<sti-til-nøglefil>]
#
# Nøglen skrives som standard til ~/.ssh/pages_deploy_key — aldrig ind i repoet.
#   - Den offentlige del (<fil>.pub) tilføjes som deploy key med skriveadgang på Pages-repoet.
#   - Den private del gemmes som secret PAGES_DEPLOY_KEY i det private repo.

set -euo pipefail

KEY_FILE="${1:-$HOME/.ssh/pages_deploy_key}"

if [[ -e "$KEY_FILE" ]]; then
    echo "Fejl: $KEY_FILE findes allerede. Slet den først, eller angiv en anden sti." >&2
    exit 1
fi

mkdir -p "$(dirname "$KEY_FILE")"
ssh-keygen -t ed25519 -C "deploy-to-pages" -f "$KEY_FILE" -N ""

echo ""
echo "Offentlig nøgle (deploy key på Pages-repoet): $KEY_FILE.pub"
echo "Privat nøgle (secret PAGES_DEPLOY_KEY):       $KEY_FILE"
