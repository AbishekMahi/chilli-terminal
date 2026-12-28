# Chilli's prompt styles for bash, read only when Settings chose one. Works with the bash 3.2 of macOS. As in prompt.zsh: only
# over the prompt of macOS or of bash itself, no program is started, and the last sign follows a non-breaking space.
# PS1 is a fixed text that names variables; what a variable expands to is not run again, so names with $( ) stay text.
_chilli_nbsp=$'\xc2\xa0'
_chilli_ps= _chilli_top= _chilli_clock=

# $1 text -> REPLY: without control, direction and zero width characters, and no non-breaking space
_chilli_clean() {
  local s=${1//[[:cntrl:]]/} c
  for c in $'\xe2\x80'{$'\x8b',$'\x8c',$'\x8d',$'\x8e',$'\x8f',$'\xa8',$'\xa9',$'\xaa',$'\xab',$'\xac',$'\xad',$'\xae'} \
    $'\xe2\x81'{$'\xa0',$'\xa6',$'\xa7',$'\xa8',$'\xa9'} $'\xef\xbb\xbf'; do
    s=${s//"$c"/}
  done
  REPLY=${s//$'\xc2\xa0'/ }
}

# $1 text, $2 characters -> REPLY: no longer than that, keeping the end
_chilli_short() {
  local s=$1 max=$2 tail
  [ ${#s} -gt 200 ] && s=${s:${#s}-200}
  case $s in *[!\ -~]*) max=$((max * 2 / 3)) ;; esac # wide letters take two columns
  if [ ${#s} -gt $max ]; then
    tail=${s##*/}
    if [ "$tail" != "$s" ] && [ $((${#tail} + 2)) -le $max ]; then
      s=…/$tail
    else
      s=…${s:${#s}-max+1}
    fi
  fi
  REPLY=$s
}

# $1 file, $2 characters -> REPLY: the start of an ordinary file as text
_chilli_read() {
  REPLY=
  [ -f "$1" ] || return 1
  IFS= read -r -n "$2" -d '' REPLY 2>/dev/null <"$1"
  return 0
}

_chilli_branch() {
  local d=$PWD g line i
  for ((i = 0; i < 40; i++)); do
    g=$d/.git
    if [ -f "$g" ]; then
      _chilli_read "$g" 1024
      line=${REPLY%%$'\n'*}
      line=${line%$'\r'}
      case $line in 'gitdir: '*) g=${line#gitdir: } ;; *) break ;; esac
      case $g in /*) ;; *) g=$d/$g ;; esac
    fi
    if [ -e "$g" ]; then
      _chilli_read "$g/HEAD" 300
      line=${REPLY%%$'\n'*}
      line=${line%$'\r'}
      case $line in
        'ref: refs/heads/'*) _chilli_clean "${line#ref: refs/heads/}" ;;
        *[!0-9a-f]* | '') REPLY= ;;
        *) if [ ${#line} -ge 40 ]; then REPLY=${line:0:7}; else REPLY=; fi ;;
      esac
      return
    fi
    [ "$d" = / ] || [ -z "$d" ] && break
    d=${d%/*}
    d=${d:-/}
  done
  REPLY=
}

_chilli_node() {
  local f v= re
  REPLY=
  [ -f "$PWD/package.json" ] || return
  for f in "$PWD/.nvmrc" "$PWD/.node-version"; do
    _chilli_read "$f" 64 && v=${REPLY%%$'\n'*}
    [ -n "$v" ] && break
  done
  if [ -z "$v" ]; then
    _chilli_read "$PWD/package.json" 8192 # bash reads byte by byte
    re='"engines"[[:space:]]*:[[:space:]]*\{[^{}]*"node"[[:space:]]*:[[:space:]]*"([^"\]{1,30})"'
    [[ $REPLY =~ $re ]] && v=${BASH_REMATCH[1]}
  fi
  v=${v//[^0-9a-zA-Z.<>=~^*| -]/}
  v=${v#v}
  REPLY=${v:0:16}
}

# $1 = exit code of the last command
_chilli_styled() {
  local code=$1 dir branch node= cols=${COLUMNS:-80} max used right gap clock=
  if [ -z "$_chilli_ps" ]; then
    # only over a prompt nobody chose
    if { [ "$PS1" = '\h:\W \u\$ ' ] || [ "$PS1" = '\s-\v\$ ' ]; } && shopt -q promptvars && [ ${#_chilli_nbsp} = 1 ]; then
      # \A is the time: bash 3.2 cannot put it into a variable without starting a program
      PS1='${_chilli_top}${_chilli_clock:+  \A}${_chilli_ps}'
    else
      _chilli_style_name=
      return
    fi
  fi
  case $PS1 in *'${_chilli_ps}'*) ;; *) return ;; esac # your own setting took the prompt over

  # \001 and \002 around what takes no column, as \[ and \] do in PS1 itself
  local o=$'\001\e[' z=$'m\002' nb=$_chilli_nbsp
  local off=${o}0$z blue=${o}34$z pink=${o}35$z green=${o}32$z red=${o}31$z dim=${o}90$z
  local state=$green mark=✓
  if [ "$code" != 0 ]; then state=$red mark="✗ $code"; fi
  _chilli_branch
  branch=$REPLY
  if [ "$PWD" = "$HOME" ]; then dir='~'
  elif [ -n "$HOME" ] && [ "${PWD#"$HOME"/}" != "$PWD" ]; then dir='~'/${PWD#"$HOME"/}
  else dir=$PWD
  fi
  _chilli_clean "$dir"
  dir=$REPLY
  if [ -n "$branch" ]; then
    max=$((cols >= 56 ? cols * 2 / 5 : cols / 4))
    [ $max -gt 32 ] && max=32
    [ $max -lt 8 ] && max=8
    _chilli_short "$branch" $max
    branch=$REPLY
  fi
  case $_chilli_style_name in
    arrows) used=$((12 + (${#branch} ? ${#branch} + 5 : 0) + (cols >= 60 ? 16 : 1))) ;;
    twolines) used=$((8 + (${#branch} ? ${#branch} + 4 : 0))) ;;
    blocks)
      [ $cols -lt 44 ] && branch=
      used=$((21 + ${#mark} + (${#branch} ? ${#branch} + 5 : 0))) ;;
    *) used=$((4 + (${#branch} ? ${#branch} + 3 : 0) + (cols >= 60 ? 24 : 4))) ;;
  esac
  max=$((cols - used))
  [ $max -gt 48 ] && max=48
  [ $max -lt 6 ] && max=6
  _chilli_short "$dir" $max
  dir=$REPLY
  local bold=${o}1$z e=$'\xee\x82\xb0' b=$'\xee\x82\xa0' rev=${o}7$z plain=${o}27$z nobg=${o}49$z
  case $_chilli_style_name in
    clean)
      _chilli_ps=$bold$blue$dir$off${branch:+ $pink($branch)$off}$nb${state}›$off' ' ;;
    arrows)
      local sys=$'\xef\x85\xb9' next=${o}42$z
      [ "$code" != 0 ] && next=${o}41$z
      case $OSTYPE in linux*) sys=$'\xef\x85\xbc' ;; esac
      _chilli_ps="$dim$rev $sys $plain${o}44$z$e$nobg$blue$rev $dir $plain"
      if [ -n "$branch" ]; then
        _chilli_ps+="$blue${o}45$z$e$nobg$pink$rev $b $branch $plain$pink$next$e"
      else
        _chilli_ps+="$blue$next$e"
      fi
      _chilli_ps+="$nobg$state$rev $mark$nb$plain$e$off " ;;
    twolines | blocks)
      local time=7
      _chilli_node
      node=$REPLY
      clock=1
      used=$((3 + ${#dir} + (${#branch} ? ${#branch} + 4 : 0)))
      right=$(((${#node} ? ${#node} + 8 : 0) + ${#mark} + 7))
      if [ $_chilli_style_name = blocks ]; then
        time=11 right=$((right + 10)) used=$((used + 9 + (${#branch} ? 1 : 0)))
      fi
      if [ $((cols - used - right - 1)) -lt 2 ]; then
        clock=
        right=$((right - time))
      fi
      if [ $((cols - used - right - 1)) -lt 2 ] && [ -n "$node" ]; then
        right=$((right - ${#node} - 8))
        node=
      fi
      max=$((cols - used - right - 1))
      [ $max -lt 1 ] && max=1
      printf -v gap "%${max}s" ''
      _chilli_clock=$clock
      _chilli_ps="$off"$'\n'"${dim}╰─$off$nb${state}❯$off "
      if [ $_chilli_style_name = blocks ]; then
        # \A stands between the two texts, so the block of the time begins in the first and ends in the second
        local l=$'\xee\x82\xb2' to=$'\xee\x82\xb4' os=$'\xef\x85\xb9' white=${o}37$z result=$dim under=${o}100$z
        [ "$code" != 0 ] && result=$red under=${o}41$z
        case $OSTYPE in linux*) os=$'\xef\x85\xbc' ;; esac
        _chilli_top="${dim}╭─$white"$'\xee\x82\xb6'"$rev $os $plain${o}44$z$e$nobg$blue$rev "$'\xef\x81\xbc'" $dir $plain"
        [ -n "$branch" ] && _chilli_top+="${o}43$z$e$nobg${o}33$z$rev $b $branch $plain"
        _chilli_top+="$e$off$gap"
        [ -n "$node" ] && _chilli_top+="$green$l$rev node $node $plain${o}42$z"
        _chilli_top+="$result$l$nobg$rev $mark $plain"
        [ -n "$clock" ] && _chilli_top+="$under$white$l$nobg$rev" _chilli_ps=" "$'\xef\x80\x97'" $plain$to$dim─╮$_chilli_ps"
        [ -n "$clock" ] || _chilli_ps="$to$dim─╮$_chilli_ps"
        return
      fi
      _chilli_top="${dim}╭─$off $bold$blue$dir$off${branch:+  $pink$b $branch$off}$gap${node:+${green}node $node$off   }$state$mark$off$dim" ;;
  esac
}
