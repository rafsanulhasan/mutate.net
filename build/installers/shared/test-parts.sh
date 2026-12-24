#!/bin/sh
# Checks which parts install.sh picks, against the rules in docs/installation.md.
#
#   build/installers/shared/test-parts.sh artifacts/installers/install.sh        (the script that build/installers/build.sh wrote)
#
# Run it after changing "choose", also with the awk of macOS: AWK=original-awk (apt install original-awk).
set -eu
script="$(mktemp)"
trap 'rm -f "${script:?}"' EXIT
# Its functions, without running it.
sed -e 's/^main "\$@"$//' -e 's/^set -eu$//' "$1" > "$script"
. "$script"
if [ -n "${AWK:-}" ]; then awk() { command $AWK "$@"; }; fi

failed=0
# t <expected parts> <installed parts> <--components> <--add> <--remove>
t() {
  expected="$1"
  shift
  actual="$(choose "$@" 2>&1 | tr '\n' ' ' | sed 's/ $//')"
  [ "$actual" = "$expected" ] || { echo "choose $*"; echo "  expected: $expected"; echo "  actual:   $actual"; failed=1; }
}

ALL="$(parts | cut -d'|' -f1 | tr '\n' ' ' | sed 's/ $//')"
NET="csharp dotnet-runner-mtp dotnet-runner-vstest dotnet-framework-xunit dotnet-framework-nunit dotnet-framework-mstest dotnet-framework-tunit dotnet-framework-bunit dotnet-framework-property dotnet-framework-architecture"
JS="js js-runner-vitest js-runner-jest js-runner-karma js-runner-tap js-runner-command js-framework-mocha js-framework-jasmine js-framework-cucumber"
R="reporter-html reporter-markdown reporter-pdf reporter-stryker reporter-toon reporter-github reporter-dashboard"
t "$ALL" all "" "" ""
t "$ALL" js, all "" ""
t "$JS $R tool-suggest-tests tool-ts-checker" all js "" ""
t "js js-runner-vitest reporter-html tool-suggest-tests tool-ts-checker" all js-runner-vitest,reporter-html "" ""
t "csharp dotnet-runner-mtp dotnet-runner-vstest dotnet-framework-xunit $R tool-suggest-tests" all csharp,dotnet-framework-xunit "" ""
t "$NET tool-suggest-tests" all csharp,reporter-json "" ""
t "$(echo "$ALL" | sed 's/ rust / /; s/ tool-suggest-tests / /')" all all,-rust,-tool-suggest-tests "" ""
t "$(echo "$NET" | sed 's/csharp/csharp fsharp/') $R tool-suggest-tests" all fsharp "" ""
t "$(echo "$ALL" | sed 's/ rust / /')" all -rust "" ""
t "csharp dotnet-runner-mtp" core,csharp,dotnet-runner-mtp "" "" ""
t "$JS rust tool-ts-checker" core,rust "" js ""
t "js js-runner-jest rust tool-ts-checker" core,rust "" js-runner-jest ""
t "$(echo "$ALL" | sed 's/csharp fsharp.*architecture js/js/')" all "" "" csharp
t 'mutate.net: there is no part "karma"; --list shows them.' all js,karma "" ""
t 'mutate.net: there is no part "x"; --list shows them.' all "" "" x
[ "$failed" = 0 ] && echo "The parts are right."
exit "$failed"
