# Chilli's prompt styles for zsh, read only when Settings chose one. Nothing of yours is edited, and the style is put only over
# the prompt of macOS or of zsh itself: a prompt of your own (a theme, Starship, Oh My Posh, Powerlevel10k, Pure) stays.
# The prompt starts no program. Folder and branch names are data: they go into psvar, which zsh shows as it is (%v).
# The last sign follows a non-breaking space: by that Chilli knows an empty prompt (app/UiFence.cs has the same shapes).
zmodload zsh/system 2>/dev/null

typeset -g _chilli_nbsp=$'\u00a0' _chilli_ps= _chilli_code=0

# $1 text -> REPLY: without control, direction and zero width characters, and no non-breaking space
_chilli_clean() {
  local s=$1
  s=${s//[[:cntrl:]]/}
  s=${s//[$'\u200b'-$'\u200f'$'\u2028'-$'\u202e'$'\u2060'-$'\u2069'$'\ufeff']/}
  REPLY=${s//$'\u00a0'/ }
}

# $1 text, $2 columns -> REPLY: no wider than that, keeping the end
_chilli_short() {
  local s=$1
  local -i max=$2
  (( ${#s} > 200 )) && s=${s[-200,-1]}
  if (( ${(m)#s} > max )); then
    local tail=${s:t}
    if [[ $s == */* ]] && (( ${(m)#tail} + 2 <= max )); then
      s=…/$tail
    else
      while (( ${(m)#s} > max - 1 )); do s=${s[2,-1]}; done
      s=…$s
    fi
  fi
  REPLY=$s
}

# $1 file, $2 bytes -> REPLY: the start of an ordinary file as text
_chilli_read() {
  local v=
  REPLY=
  [[ -f $1 ]] || return 1
  { sysread -s $2 v < $1 } 2>/dev/null
  REPLY=$v
}

# REPLY: the branch of the folder, read from .git/HEAD as text; a short commit id when no branch is checked out
_chilli_branch() {
  local d=$PWD g line
  local -i i
  for (( i = 0; i < 40; i++ )); do
    g=$d/.git
    if [[ -f $g ]]; then # a worktree or submodule: a file that names the git folder
      _chilli_read $g 1024
      line=${REPLY%%[$'\r\n']*}
      [[ $line == 'gitdir: '* ]] || break
      g=${line#gitdir: }
      [[ $g == /* ]] || g=$d/$g
    fi
    if [[ -e $g ]]; then
      _chilli_read $g/HEAD 300
      line=${REPLY%%[$'\r\n']*}
      if [[ $line == 'ref: refs/heads/'* ]]; then
        _chilli_clean ${line#ref: refs/heads/}
      elif [[ ${#line} -ge 40 && $line != *[^0-9a-f]* ]]; then
        REPLY=${line[1,7]}
      else
        REPLY=
      fi
      return
    fi
    [[ $d == / ]] && break
    d=${d:h}
  done
  REPLY=
}

# REPLY: the Node version a folder with a package.json asks for, read as text
_chilli_node() {
  local f v=
  REPLY=
  [[ -f $PWD/package.json ]] || return
  for f in $PWD/.nvmrc $PWD/.node-version; do
    _chilli_read $f 64 && v=${REPLY%%[$'\r\n']*}
    [[ -n $v ]] && break
  done
  if [[ -z $v ]]; then
    _chilli_read $PWD/package.json 65536
    local re='"engines"[[:space:]]*:[[:space:]]*\{[^{}]*"node"[[:space:]]*:[[:space:]]*"([^"\]{1,30})"'
    [[ $REPLY =~ $re ]] && v=$match[1]
  fi
  local keep='[^0-9a-zA-Z.<>=~^*| -]'
  v=${v//${~keep}/}
  v=${v#v}
  REPLY=${v[1,16]}
}

# fills psvar: 1 folder, 2 branch, 3 exit code of a failed command, 4 Node version, 5 gap, 6 = the time fits
_chilli_fill() {
  emulate -L zsh
  local dir branch= node= code= gap= clock=
  local -i cols=${COLUMNS:-80} max used right
  (( _chilli_code )) && code=$_chilli_code
  _chilli_branch
  branch=$REPLY
  if [[ $PWD == $HOME ]]; then dir='~'
  elif [[ -n $HOME && $PWD == $HOME/* ]]; then dir='~'${PWD#$HOME}
  else dir=$PWD
  fi
  _chilli_clean $dir
  dir=$REPLY
  if [[ -n $branch ]]; then
    (( max = cols >= 56 ? cols * 2 / 5 : cols / 4, max = max > 32 ? 32 : max < 8 ? 8 : max ))
    _chilli_short $branch $max
    branch=$REPLY
  fi
  case $_chilli_style_name in
    arrows) # all the rest of the line but the other segments and room to type
      (( used = 12 + (${#branch} ? ${(m)#branch} + 5 : 0) + (cols >= 60 ? 16 : 1) )) ;;
    twolines) (( used = 8 + (${#branch} ? ${(m)#branch} + 4 : 0) )) ;;
    blocks) # both ends of the line and the result always stay
      (( cols < 44 )) && branch=
      (( used = 22 + (${#code} ? ${#code} + 1 : 0) + (${#branch} ? ${(m)#branch} + 5 : 0) )) ;;
    *) (( used = 4 + (${#branch} ? ${(m)#branch} + 3 : 0) + (cols >= 60 ? 24 : 4) )) ;;
  esac
  (( max = cols - used, max = max > 48 ? 48 : max < 6 ? 6 : max ))
  _chilli_short $dir $max
  dir=$REPLY
  if [[ $_chilli_style_name == (twolines|blocks) ]]; then
    local -i time=7
    _chilli_node
    node=$REPLY
    clock=1
    (( used = 3 + ${(m)#dir} + (${#branch} ? ${(m)#branch} + 4 : 0) ))
    (( right = (${#node} ? ${#node} + 8 : 0) + (${#code} ? ${#code} + 2 : 1) + time ))
    if [[ $_chilli_style_name == blocks ]]; then
      (( time = 10, right += 9, used += 9 + (${#branch} ? 1 : 0) ))
    fi
    if (( cols - used - right - 1 < 2 )); then
      clock=
      (( right -= time ))
    fi
    if (( cols - used - right - 1 < 2 )) && [[ -n $node ]]; then
      (( right -= ${#node} + 8 ))
      node=
    fi
    (( max = cols - used - right - 1, max = max < 1 ? 1 : max ))
    gap=${(l:max:: :)}
  fi
  psvar=("$dir" "$branch" "$code" "$node" "$gap" "$clock")
}

# the prompt text of a style: fixed for good, so that what a virtualenv puts before it stays
_chilli_text() {
  local nb=$'%{\u00a0%G%}' e=$'%{\ue0b0%G%}' b=$'%{\ue0a0%G%}' sys=$'%{\uf179%G%}'
  [[ $OSTYPE == linux* ]] && sys=$'%{\uf17c%G%}'
  case $_chilli_style_name in
    clean)
      _chilli_ps='%B%F{4}%1v%f%b%(2V. %F{5}(%2v%)%f.)'$nb'%(3V.%F{1}.%F{2})›%f ' ;;
    arrows)
      # a segment is a colour shown in reverse, so its text has the background colour of every theme
      _chilli_ps='%F{8}%S '$sys' %s%K{4}'$e'%k%F{4}%S %1v %s'
      _chilli_ps+='%(2V.%F{4}%K{5}'$e'%k%F{5}%S '$b' %2v %s%(3V.%F{5}%K{1}.%F{5}%K{2}).%(3V.%F{4}%K{1}.%F{4}%K{2}))'$e'%k'
      _chilli_ps+='%(3V.%F{1}%S ✗ %3v'$nb'%s%k'$e'.%F{2}%S ✓'$nb'%s%k'$e')%f ' ;;
    twolines)
      _chilli_ps='%F{8}╭─%f %B%F{4}%1v%f%b%(2V.  %F{5}'$b' %2v%f.)%5v%(4V.%F{2}node %4v%f   .)'
      _chilli_ps+='%(3V.%F{1}✗ %3v.%F{2}✓)%f%(6V.  %F{8}%D{%H:%M}%f.)'$'\n''%F{8}╰─%f'$nb'%(3V.%F{1}.%F{2})❯%f ' ;;
    blocks)
      # coloured blocks from both ends of the line; a block is a colour in reverse, as in arrows
      local l=$'%{\ue0b2%G%}' from=$'%{\ue0b6%G%}' to=$'%{\ue0b4%G%}' open=$'%{\uf07c%G%}' time=$'%{\uf017%G%}'
      _chilli_ps='%F{8}╭─%F{7}'$from'%S '$sys' %s%K{4}'$e'%k%F{4}%S '$open' %1v %s%(2V.%K{3}'$e'%k%F{3}%S '$b' %2v %s.)'$e'%f%5v'
      _chilli_ps+='%(4V.%F{2}'$l'%S node %4v %s.)%(3V.%F{1}.%F{8})%(4V.%K{2}.)'$l'%k%S %(3V.✗ %3v.✓) %s'
      _chilli_ps+='%(6V.%(3V.%K{1}.%K{8})%F{7}'$l'%k%S %D{%H:%M} '$time' %s.)'$to'%F{8}─╮%f'
      _chilli_ps+=$'\n''%F{8}╰─%f'$nb'%(3V.%F{1}.%F{2})❯%f ' ;;
  esac
}

# runs after the other hooks of this file, so that the session's first command has finished
_chilli_styled() {
  _chilli_code=$?
  emulate -L zsh
  if [[ -z $_chilli_ps ]]; then
    _chilli_code=0 # before the first command there is no result: what the start files left is not one
    # only over a prompt nobody chose
    if [[ ($PROMPT == '%n@%m %1~ %# ' || $PROMPT == '%m%# ') && -z $RPROMPT && ${#_chilli_nbsp} == 1 ]] &&
      (( ! $+functions[p10k] && ! $+functions[_p9k_precmd] && ! $+functions[prompt_pure_precmd] )); then
      _chilli_text
    fi
    if [[ -z $_chilli_ps ]]; then
      precmd_functions=(${precmd_functions:#_chilli_styled})
      return
    fi
    PROMPT=$_chilli_ps
  fi
  # a theme or your own setting took the prompt over: then it is yours
  [[ $PROMPT == *"$_chilli_ps"* ]] && _chilli_fill
}

# a new width: the line is made again. Defined before your .zshrc, so a handler there replaces it, and never over one that
# is there already.
if (( ! $+functions[TRAPWINCH] )); then
  TRAPWINCH() {
    if [[ -n $_chilli_ps && $PROMPT == *"$_chilli_ps"* ]]; then
      _chilli_fill
      zle && zle reset-prompt
    fi
    return 0
  }
fi
