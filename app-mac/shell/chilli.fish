# Chilli shell integration for fish (used with --init-command)
function _chilli_cwd --on-event fish_prompt; printf '\e]9;9;%s\a' "$PWD"; end
set -q CHILLI_BIN; and not contains -- $CHILLI_BIN $PATH; and set -gx PATH $PATH $CHILLI_BIN
function _chilli_first --on-event fish_prompt
  functions -e _chilli_first
  # a claude you type here is told that it runs in Chilli; your own function, subcommands and -p stay as they are
  if set -q CHILLI_AGENT_NOTE; and not functions -q claude
    function claude
      set -l add 1
      if test (count $argv) -gt 0; and not string match -qr -- '^-|\s' "$argv[1]"; set add 0; end
      for x in $argv; if string match -qr -- '^(-p|--print|-v|--version|-h|--help|--bare|--(append-)?system-prompt.*)$' "$x"; set add 0; end; end
      if test $add = 1; command claude --append-system-prompt "$CHILLI_AGENT_NOTE" $argv; else; command claude $argv; end
    end
  end
  # the same for codex, unless its settings have a note of your own
  if set -q CHILLI_AGENT_NOTE; and not functions -q codex
    function codex
      set -l add 1
      if test (count $argv) -gt 0; and not string match -qr -- '^-|\s|^(resume|fork)$' "$argv[1]"; set add 0; end
      set -l home $HOME/.codex; set -q CODEX_HOME; and set home $CODEX_HOME
      if grep -qs '^[[:space:]]*developer_instructions' $home/config.toml; set add 0; end
      if test $add = 1; command codex -c "developer_instructions=$CHILLI_AGENT_NOTE" $argv; else; command codex $argv; end
    end
  end
  if set -q CHILLI_RUN; set -l c $CHILLI_RUN; set -e CHILLI_RUN; eval $c; end
end
