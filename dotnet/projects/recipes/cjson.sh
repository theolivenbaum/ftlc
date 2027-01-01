# cJSON: reads and writes JSON; its own tests
S=$SRC/cjson
build() {
  for t in parse_examples parse_number parse_hex4 parse_string parse_array parse_object parse_value print_string print_number print_array print_object print_value misc_tests parse_with_opts compare_tests cjson_add readme_examples minify_tests; do echo $t; done > tests.list
  xargs -P $JOBS -I{} $CC $OPT -I$S -I$S/tests -I$S/tests/unity/src -I$S/tests/unity/extras/fixture/src $S/tests/{}.c $S/tests/unity/src/unity.c -lm -o {} < tests.list
  cat > m.c <<'C'
#include "cJSON.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
int main(int n, char **v) { FILE *f = fopen(v[1], "rb"); fseek(f, 0, 2); long s = ftell(f); rewind(f); char *b = malloc(s + 1); b[fread(b, 1, s, f)] = 0; size_t sum = 0;
  for (int i = atoi(v[2]); i > 0; i--) { cJSON *j = cJSON_Parse(b); char *o = cJSON_Print(j); sum += strlen(o); if (i == 1 && n > 3) puts(o); free(o); cJSON_Delete(j); } printf("%zu\n", sum); }
C
  $CC $OPT -I$S m.c $S/cJSON.c -lm -o main
}
check() { ln -sfn $S/tests/inputs inputs; while read t; do ./$t | sed 's/^.*unity_setup\|^[^ ]*\/tests\///' | tail -3; done < tests.list; ./main $DATA/json 1 print | sha256sum; }
bench() { time_of read-write './main $DATA/json 8'; }
