#!/usr/bin/env bash
# Builds this project once per case and checks the expected DDD diagnostic (and that the clean build has none).
cd "$(dirname "$0")"
fails=0
check() {   # case, expected id (or "none")
  local out ids
  out=$(dotnet build -nologo -p:Case="$1" 2>&1)
  ids=$(grep -oE "(error|warning) DDD[0-9]+" <<<"$out" | sort -u | tr '\n' ' ')
  if [[ "$2" == none && -z "$ids" && "$out" == *"Build succeeded"* ]] || [[ "$2" != none && "$ids" == *"error $2"* ]]; then
    echo "  PASS  ${1:-clean}: ${ids:-no DDD diagnostic}"
  else
    echo "  FAIL  ${1:-clean}: expected $2, got: ${ids:-none}"; grep -E " error " <<<"$out" | sort -u | head -5; fails=$((fails+1))
  fi
}
check ""                        none
check CASE_DDD006_ONE_TO_ONE    DDD006
check CASE_DDD006_FK            DDD006
check CASE_DDD006_HOOK          DDD006
check CASE_DDD007               DDD007
check CASE_DDD008_NEITHER       DDD008
check CASE_DDD008_BOTH          DDD008
check CASE_DDD009               DDD009
check CASE_DDD010               DDD010
[[ $fails == 0 ]] && echo "ALL PASS" || echo "$fails FAILED"
exit $fails
