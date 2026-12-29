#!/usr/bin/env bash
# Diz ao CI quais partes testar: imprime api=true|false e web=true|false.
# Na main, compara com o commit anterior do push (ANTES). Nas demais, a branch inteira com a main.
set -euo pipefail

if [ "$GITHUB_REF" = refs/heads/main ]; then
  intervalo="$ANTES..HEAD"
else
  intervalo="origin/${GITHUB_BASE_REF:-main}...HEAD"
fi

# Sem --no-renames, um arquivo movido apareceria só no destino.
if ! arquivos=$(git -c core.quotepath=off diff --no-renames --name-only "$intervalo"); then
  echo "Não foi possível comparar $intervalo; todas as partes vão rodar." >&2
  arquivos=desconhecido
fi
printf 'Arquivos alterados:\n%s\n' "$arquivos" >&2

api=false web=false
while IFS= read -r arquivo; do
  case "$arquivo" in
    '' | docs/* | README.md) ;;
    backend/* | global.json) api=true ;;
    frontend/*) web=true ;;
    *) api=true web=true ;; # contracts/, .github/ e o que não for conhecido
  esac
done <<<"$arquivos"

echo "api=$api"
echo "web=$web"
