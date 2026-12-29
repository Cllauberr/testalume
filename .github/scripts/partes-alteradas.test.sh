#!/usr/bin/env bash
# Confere partes-alteradas.sh em um repositório temporário.
set -euo pipefail
script="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/partes-alteradas.sh"
pasta=$(mktemp -d)
trap 'rm -rf "$pasta"' EXIT
cd "$pasta"
git init -q
git config user.name teste
git config user.email teste@localhost
git config commit.gpgsign false
git config core.autocrlf false
unset GITHUB_BASE_REF

commit() {
  local arquivo
  for arquivo in "$@"; do
    mkdir -p "$(dirname "$arquivo")"
    echo "$RANDOM$RANDOM" >>"$arquivo"
  done
  git add -A
  git commit -qm "$*"
}

erros=0
# confere <caso> <ref> <commit anterior> <api> <web>
confere() {
  local obtido
  obtido=$(GITHUB_REF=$2 ANTES=$3 bash "$script" 2>/dev/null | xargs)
  if [ "$obtido" = "api=$4 web=$5" ]; then
    echo "ok: $1 ($obtido)"
  else
    echo "FALHOU: $1: esperado api=$4 web=$5, obtido $obtido"
    erros=1
  fi
}

commit backend/movido.cs README.md
base=$(git rev-parse HEAD)
git update-ref refs/remotes/origin/main "$base"

# branch <caso> <api> <web> <arquivos do 1º commit> [arquivos do 2º commit]
branch() {
  git checkout -q --detach "$base"
  commit $4
  [ -z "${5:-}" ] || commit $5
  confere "$1" refs/heads/tarefa "" "$2" "$3"
}
branch "só frontend" false true "frontend/src/a.tsx"
branch "só backend" true false "backend/src/a.cs"
branch "global.json" true false "global.json"
branch "contracts" true true "contracts/api.yaml"
branch "só documentação" false false "docs/a.md docs/decisões.md README.md"
branch "workflow" true true ".github/workflows/ci.yml"
branch "caminho desconhecido" true true "novo.txt"
branch "backend com acento" true false "backend/ação.cs"
branch "backend e depois documentação" true false "backend/src/a.cs" "docs/a.md"
branch "backend e frontend em commits separados" true true "backend/src/a.cs" "frontend/a.ts"

git checkout -q --detach "$base"
mkdir docs
git mv backend/movido.cs docs/movido.cs
git commit -qm mover
confere "arquivo movido para fora do backend" refs/heads/tarefa "" true false

# A main avança no backend; a branch, criada antes, só mexe na interface.
git checkout -q --detach "$base"
commit backend/src/b.cs
git update-ref refs/remotes/origin/main HEAD
branch "main avançou depois da branch" false true "frontend/a.ts"

git checkout -q --detach "$base"
commit backend/src/a.cs
commit frontend/a.ts
anterior=$(git rev-parse HEAD)
commit docs/a.md
confere "push de documentação na main" refs/heads/main "$anterior" false false
confere "push de vários commits na main" refs/heads/main "$base" true true
confere "commit anterior inexistente" refs/heads/main 0000000000000000000000000000000000000000 true true

exit $erros
