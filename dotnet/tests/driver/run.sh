#!/bin/sh
# run.sh SCRIPT COMMAND...: runs a script in an empty directory; `ftlc` in it is the command. Another compiler's
# output (the original's) can be had in the same way, to compare.
script=$(realpath "$1"); shift
command="$*"
dir=$(mktemp -d); trap 'rm -rf "$dir"' EXIT
cd "$dir" || exit 1
export HOME="$dir" XDG_CACHE_HOME="$dir/.cache" NO_COLOR=1 LC_ALL=C
unset CPATH C_INCLUDE_PATH FORCE_COLOR FTLC_CACHE
ftlc() { $command "$@"; }
# `try ARGS`: the command, its output and its exit code.
try() { echo "\$ ftlc $*"; ftlc "$@"; r=$?; [ $r = 0 ] || echo "exit $r"; }
# `launch PROGRAM`: the same for a compiled program, without the shell's word on signals.
launch() { echo "\$ $*"; (exec "$@") 2>&1; r=$?; [ $r = 0 ] || echo "exit $r"; }
. "$script" 2>&1 | sed -E "s/0x7ff[0-9a-f]+/0x7ff?/g; s|$dir|DIR|g"
