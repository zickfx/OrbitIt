#!/usr/bin/env sh
# Prepara el código para hacerlo público con un historial nuevo (un solo commit, sin el pasado).
#   sh tools/abrir-codigo.sh <carpeta-destino> "<mensaje del commit>"
# Copia solo lo que está en git hoy (LEEME.md y tools/signing.json quedan fuera) a un repositorio
# nuevo con un commit inicial firmado con la dirección privada de GitHub. No sube nada: para
# publicarlo, crea el repo en GitHub y haz push desde esa carpeta.
set -e
dest="$1"; msg="${2:-OrbitIt: código abierto}"
[ -n "$dest" ] || { echo "uso: sh tools/abrir-codigo.sh <carpeta> [mensaje]"; exit 2; }
[ ! -e "$dest" ] || { echo "$dest ya existe"; exit 2; }
src="$(git rev-parse --show-toplevel)"
mkdir -p "$dest"
git -C "$src" archive HEAD | tar -x -C "$dest"
cd "$dest"
git init -q -b main
git add -A
if git grep -nIiE "rxlxslyrics|C:/Users/|C:\\\\\\\\Users\\\\\\\\[A-Z]" -- . ':!desarrollo/pruebas' >/dev/null; then echo "Revisa: quedan datos personales"; git grep -nIiE "rxlxslyrics|C:/Users/" -- . ':!desarrollo/pruebas'; exit 1; fi
GIT_AUTHOR_NAME=Zick GIT_AUTHOR_EMAIL=zickfx@users.noreply.github.com GIT_COMMITTER_NAME=Zick GIT_COMMITTER_EMAIL=zickfx@users.noreply.github.com git commit -q -m "$msg"
echo "Listo en $dest: $(git ls-files | wc -l) archivos, 1 commit."
