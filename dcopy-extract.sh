#!/usr/bin/env bash
set -euo pipefail

fail() {
  printf 'dcopy: %s\n' "$*" >&2
  exit 1
}

need() {
  command -v "$1" >/dev/null 2>&1 || fail "missing command: $1"
}

trim() {
  local value="$1"
  value="${value#"${value%%[![:space:]]*}"}"
  value="${value%"${value##*[![:space:]]}"}"
  printf '%s' "$value"
}

paste_end_marker() {
  printf '%s' "${DCOPY_PASTE_END:-DCOPY_END}"
}

read_clipboard() {
  if command -v wl-paste >/dev/null 2>&1; then
    wl-paste && return
  fi

  if command -v xclip >/dev/null 2>&1; then
    xclip -selection clipboard -o && return
  fi

  if command -v xsel >/dev/null 2>&1; then
    xsel --clipboard --output && return
  fi

  if command -v pbpaste >/dev/null 2>&1; then
    pbpaste && return
  fi

  if command -v termux-clipboard-get >/dev/null 2>&1; then
    termux-clipboard-get && return
  fi

  if command -v win32yank.exe >/dev/null 2>&1; then
    win32yank.exe -o --lf && return
  fi

  if command -v clipboard >/dev/null 2>&1; then
    clipboard && return
  fi

  if command -v cb >/dev/null 2>&1; then
    cb && return
  fi

  if command -v powershell.exe >/dev/null 2>&1; then
    powershell.exe -NoProfile -Command "[Console]::OutputEncoding=[System.Text.Encoding]::UTF8; Get-Clipboard -Raw" && return
  fi

  read_pasted_input
}

read_pasted_input() {
  [[ -r /dev/tty ]] || fail "no clipboard reader found and /dev/tty is not available for manual paste"

  local end_marker
  end_marker="$(paste_end_marker)"
  local old_stty
  old_stty="$(stty -g </dev/tty)" || fail "failed to read terminal settings"

  printf 'dcopy: no clipboard reader found.\n' >&2
  printf 'dcopy: paste DCOPY text now; terminal echo is disabled.\n' >&2
  printf 'dcopy: finish by typing %s on its own line, then press Enter.\n' "$end_marker" >&2

  trap 'stty "$old_stty" </dev/tty; printf "\n" >&2; exit 130' INT TERM
  stty -echo </dev/tty
  local line
  local status=0
  exec 3</dev/tty
  while IFS= read -r line <&3; do
    line="${line%$'\r'}"
    [[ "$line" == "$end_marker" ]] && break
    printf '%s\n' "$line"
  done || status=$?
  exec 3<&-
  stty "$old_stty" </dev/tty
  trap - INT TERM
  printf '\n' >&2

  ((status == 0)) || fail "manual paste was interrupted"
}

read_input() {
  if (($# > 0)); then
    cat -- "$@"
  else
    read_clipboard
  fi
}

write_meta_value() {
  local cache_dir="$1"
  local key="$2"
  local value="$3"
  local path="$cache_dir/$key"

  if [[ -f "$path" ]]; then
    local existing
    existing="$(cat "$path")"
    [[ "$existing" == "$value" ]] || fail "metadata mismatch for $key in $cache_dir"
    return
  fi

  printf '%s' "$value" >"$path"
}

store_chunk() {
  local chunk_file="$1"
  local end_marker
  end_marker="$(paste_end_marker)"
  local id=""
  local name=""
  local index=""
  local total=""
  local codec=""
  local encoded_length=""
  local chunk_length=""
  local chunk_sha256=""
  local archive_sha256=""
  local in_body=0
  local body_file="$TMPDIR/body-$(basename "$chunk_file").b64"

  : >"$body_file"

  while IFS= read -r raw_line || [[ -n "$raw_line" ]]; do
    local line="${raw_line%$'\r'}"

    [[ "$line" == "$end_marker" ]] && break

    if ((in_body == 0)); then
      case "$line" in
        "DCOPY2 chunk")
          ;;
        "---")
          in_body=1
          ;;
        id:*)
          id="$(trim "${line#*:}")"
          ;;
        name:*)
          name="$(trim "${line#*:}")"
          ;;
        index:*)
          index="$(trim "${line#*:}")"
          ;;
        total:*)
          total="$(trim "${line#*:}")"
          ;;
        codec:*)
          codec="$(trim "${line#*:}")"
          ;;
        encoded-length:*)
          encoded_length="$(trim "${line#*:}")"
          ;;
        chunk-length:*)
          chunk_length="$(trim "${line#*:}")"
          ;;
        chunk-sha256:*)
          chunk_sha256="$(trim "${line#*:}")"
          ;;
        archive-sha256:*)
          archive_sha256="$(trim "${line#*:}")"
          ;;
      esac
    else
      printf '%s' "$line" >>"$body_file"
    fi
  done <"$chunk_file"

  [[ "$in_body" == "1" ]] || fail "chunk missing body separator: $chunk_file"
  [[ "$id" =~ ^[0-9a-fA-F]{32}$ ]] || fail "invalid id in $chunk_file"
  [[ "$index" =~ ^[0-9]+$ ]] || fail "invalid index in $chunk_file"
  [[ "$total" =~ ^[0-9]+$ ]] || fail "invalid total in $chunk_file"
  [[ "$encoded_length" =~ ^[0-9]+$ ]] || fail "invalid encoded-length in $chunk_file"
  [[ "$chunk_length" =~ ^[0-9]+$ ]] || fail "invalid chunk-length in $chunk_file"
  [[ "$codec" == "tar.zstd.base64" ]] || fail "unsupported codec: $codec"
  [[ "$chunk_sha256" =~ ^[0-9a-fA-F]{64}$ ]] || fail "invalid chunk sha256 in $chunk_file"
  [[ "$archive_sha256" =~ ^[0-9a-fA-F]{64}$ ]] || fail "invalid archive sha256 in $chunk_file"
  ((index >= 1 && index <= total)) || fail "chunk index out of range in $chunk_file"

  local actual_length
  actual_length="$(wc -c <"$body_file" | tr -d '[:space:]')"
  [[ "$actual_length" == "$chunk_length" ]] || fail "chunk length mismatch for $id/$index"

  local actual_sha256
  actual_sha256="$(sha256sum "$body_file" | awk '{print $1}')"
  [[ "${actual_sha256,,}" == "${chunk_sha256,,}" ]] || fail "chunk sha256 mismatch for $id/$index"

  local cache_dir="$CACHE_ROOT/$id"
  mkdir -p "$cache_dir"
  write_meta_value "$cache_dir" "name" "$name"
  write_meta_value "$cache_dir" "total" "$total"
  write_meta_value "$cache_dir" "codec" "$codec"
  write_meta_value "$cache_dir" "encoded-length" "$encoded_length"
  write_meta_value "$cache_dir" "archive-sha256" "${archive_sha256,,}"

  local dest="$cache_dir/chunk-$index.b64"
  if [[ -f "$dest" ]]; then
    cmp -s "$body_file" "$dest" || fail "different content already stored for $id/$index"
  else
    cp "$body_file" "$dest"
  fi

  SEEN_IDS["$id"]=1
}

split_chunks() {
  local input_file="$1"
  mkdir -p "$TMPDIR/chunks"

  awk -v dir="$TMPDIR/chunks" '
    {
      line = $0
      sub(/\r$/, "", line)
      if (line == "DCOPY2 chunk") {
        if (out != "") {
          close(out)
        }
        n += 1
        out = sprintf("%s/%06d.txt", dir, n)
        print line > out
      } else if (out != "") {
        print line > out
      }
    }
  ' "$input_file"
}

missing_chunks() {
  local cache_dir="$1"
  local total="$2"
  local missing=()

  for ((i = 1; i <= total; i++)); do
    [[ -f "$cache_dir/chunk-$i.b64" ]] || missing+=("$i")
  done

  if ((${#missing[@]} > 0)); then
    printf '%s\n' "${missing[@]}"
  fi
}

extract_if_complete() {
  local id="$1"
  local cache_dir="$CACHE_ROOT/$id"
  local total
  local name
  local encoded_length
  local archive_sha256

  total="$(cat "$cache_dir/total")"
  name="$(cat "$cache_dir/name")"
  encoded_length="$(cat "$cache_dir/encoded-length")"
  archive_sha256="$(cat "$cache_dir/archive-sha256")"

  mapfile -t missing < <(missing_chunks "$cache_dir" "$total")
  if ((${#missing[@]} > 0)); then
    printf 'dcopy: received %s (%d/%d). Missing: %s\n' "$id" "$((total - ${#missing[@]}))" "$total" "${missing[*]}" >&2
    INCOMPLETE=1
    return
  fi

  local archive_b64="$TMPDIR/$id.b64"
  local archive_zst="$TMPDIR/$id.tar.zst"
  local archive_tar="$TMPDIR/$id.tar"
  : >"$archive_b64"

  for ((i = 1; i <= total; i++)); do
    cat "$cache_dir/chunk-$i.b64" >>"$archive_b64"
  done

  local actual_encoded_length
  actual_encoded_length="$(wc -c <"$archive_b64" | tr -d '[:space:]')"
  [[ "$actual_encoded_length" == "$encoded_length" ]] || fail "assembled encoded length mismatch for $id"

  base64 -d "$archive_b64" >"$archive_zst" || fail "base64 decode failed for $id"

  local actual_archive_sha256
  actual_archive_sha256="$(sha256sum "$archive_zst" | awk '{print $1}')"
  [[ "${actual_archive_sha256,,}" == "$archive_sha256" ]] || fail "archive sha256 mismatch for $id"

  zstd -d -c "$archive_zst" >"$archive_tar" || fail "zstd decode failed for $id"

  if tar -tf "$archive_tar" | grep -E '(^/|(^|/)\.\.(/|$)|^[A-Za-z]:|(^|/)[A-Za-z]:)' >/dev/null; then
    fail "unsafe path found in archive $id"
  fi

  tar --no-same-owner --no-same-permissions -xf "$archive_tar" -C .
  printf 'dcopy: extracted %s (%s) to %s\n' "$name" "$id" "$(pwd)"
  EXTRACTED=1
}

need awk
need base64
need sha256sum
need tar
need zstd

TMPDIR="$(mktemp -d)"
trap 'rm -rf "$TMPDIR"' EXIT

CACHE_ROOT="${XDG_CACHE_HOME:-$HOME/.cache}/dcopy"
mkdir -p "$CACHE_ROOT"

INPUT_FILE="$TMPDIR/input.txt"
read_input "$@" >"$INPUT_FILE"
split_chunks "$INPUT_FILE"

shopt -s nullglob
chunk_files=("$TMPDIR"/chunks/*.txt)
((${#chunk_files[@]} > 0)) || fail "clipboard/input does not contain DCOPY2 chunks"

declare -A SEEN_IDS=()
for chunk_file in "${chunk_files[@]}"; do
  store_chunk "$chunk_file"
done

EXTRACTED=0
INCOMPLETE=0
for id in "${!SEEN_IDS[@]}"; do
  extract_if_complete "$id"
done

if ((EXTRACTED == 0 && INCOMPLETE != 0)); then
  exit 2
fi
