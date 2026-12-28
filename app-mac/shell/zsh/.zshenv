# Chilli shell integration for zsh. Your own start files run exactly as usual: this file only gives ZDOTDIR back, reads your
# .zshenv, and adds two small hooks: tell Chilli the current folder, and run the session's first command once.
if [[ -n "$CHILLI_ZDOTDIR" ]]; then export ZDOTDIR="$CHILLI_ZDOTDIR"; else unset ZDOTDIR; fi
unset CHILLI_ZDOTDIR
[[ -r "${ZDOTDIR:-$HOME}/.zshenv" ]] && source "${ZDOTDIR:-$HOME}/.zshenv"
if [[ -o interactive ]]; then
  _chilli_cwd() { builtin print -rn -- $'\e]9;9;'"$PWD"$'\a' }
  _chilli_first() {
    precmd_functions=(${precmd_functions:#_chilli_first})
    [[ -n "$CHILLI_BIN" && ":$PATH:" != *":$CHILLI_BIN:"* ]] && export PATH="$PATH:$CHILLI_BIN"   # chilli-cli, behind your own PATH
    # a claude you type here is told that it runs in Chilli; your own function or alias, subcommands and -p stay as they are
    if [[ -n "$CHILLI_AGENT_NOTE" ]] && (( ! $+functions[claude] && ! $+aliases[claude] )); then
      functions[claude]='local x add=1; (( $# )) && [[ "$1" != -* && "$1" != *[[:space:]]* ]] && add=
        for x in "$@"; do case "$x" in -p|--print|-v|--version|-h|--help|--bare|--system-prompt*|--append-system-prompt*) add=;; esac; done
        if [[ -n "$add" && -n "$CHILLI_AGENT_NOTE" ]]; then command claude --append-system-prompt "$CHILLI_AGENT_NOTE" "$@"; else command claude "$@"; fi'
    fi
    # the same for codex, unless its settings have a note of your own
    if [[ -n "$CHILLI_AGENT_NOTE" ]] && (( ! $+functions[codex] && ! $+aliases[codex] )); then
      functions[codex]='local add=1; (( $# )) && [[ "$1" != -* && "$1" != (resume|fork) && "$1" != *[[:space:]]* ]] && add=
        grep -qs "^[[:space:]]*developer_instructions" "${CODEX_HOME:-$HOME/.codex}/config.toml" && add=
        if [[ -n "$add" && -n "$CHILLI_AGENT_NOTE" ]]; then command codex -c "developer_instructions=$CHILLI_AGENT_NOTE" "$@"; else command codex "$@"; fi'
    fi
    local c="$CHILLI_RUN"; unset CHILLI_RUN
    [[ -n "$c" ]] && { builtin eval "$c"; _chilli_cwd }
  }
  typeset -ga precmd_functions
  precmd_functions+=(_chilli_cwd _chilli_first)
  # a prompt style chosen in Settings (../prompt.zsh)
  if [[ -n "$CHILLI_PROMPT" ]]; then
    typeset -g _chilli_style_name=$CHILLI_PROMPT
    builtin source ${${(%):-%x}:h:h}/prompt.zsh
    precmd_functions+=(_chilli_styled)
  fi
  unset CHILLI_PROMPT
fi
