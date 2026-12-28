# Chilli shell integration for bash (used as --init-file): the normal login files first, then two small hooks.
[ -r /etc/profile ] && . /etc/profile
if [ -r ~/.bash_profile ]; then . ~/.bash_profile; elif [ -r ~/.bash_login ]; then . ~/.bash_login; elif [ -r ~/.profile ]; then . ~/.profile; elif [ -r ~/.bashrc ]; then . ~/.bashrc; fi
# chilli-cli can be found, behind everything your own PATH has
[ -n "$CHILLI_BIN" ] && case ":$PATH:" in *":$CHILLI_BIN:"*) ;; *) export PATH="$PATH:$CHILLI_BIN";; esac
# a claude you type here is told that it runs in Chilli; your own function or alias, subcommands and -p stay as they are
if [ -n "$CHILLI_AGENT_NOTE" ] && ! declare -F claude >/dev/null && ! alias claude >/dev/null 2>&1; then
  function claude {
    local x add=1; [ $# -gt 0 ] && case "$1" in -*|*[[:space:]]*) ;; *) add=;; esac
    for x in "$@"; do case "$x" in -p|--print|-v|--version|-h|--help|--bare|--system-prompt*|--append-system-prompt*) add=;; esac; done
    if [ -n "$add" ] && [ -n "$CHILLI_AGENT_NOTE" ]; then command claude --append-system-prompt "$CHILLI_AGENT_NOTE" "$@"; else command claude "$@"; fi
  }
fi
# the same for codex, unless its settings have a note of your own
if [ -n "$CHILLI_AGENT_NOTE" ] && ! declare -F codex >/dev/null && ! alias codex >/dev/null 2>&1; then
  function codex {
    local add=1; [ $# -gt 0 ] && case "$1" in -*|resume|fork|*[[:space:]]*) ;; *) add=;; esac
    grep -qs '^[[:space:]]*developer_instructions' "${CODEX_HOME:-$HOME/.codex}/config.toml" && add=
    if [ -n "$add" ] && [ -n "$CHILLI_AGENT_NOTE" ]; then command codex -c "developer_instructions=$CHILLI_AGENT_NOTE" "$@"; else command codex "$@"; fi
  }
fi
# a prompt style chosen in Settings (prompt.bash)
if [ -n "${CHILLI_PROMPT-}" ]; then _chilli_style_name=$CHILLI_PROMPT; . "${BASH_SOURCE[0]%/*}/prompt.bash"; fi
unset CHILLI_PROMPT
_chilli_prompt() {
  local r=$?
  printf '\033]9;9;%s\007' "$PWD"
  if [ -n "$CHILLI_RUN" ]; then local c="$CHILLI_RUN"; unset CHILLI_RUN; eval "$c"; printf '\033]9;9;%s\007' "$PWD"; fi
  [ -n "${_chilli_style_name-}" ] && _chilli_styled $r
  return $r
}
PROMPT_COMMAND="_chilli_prompt${PROMPT_COMMAND:+;$PROMPT_COMMAND}"
