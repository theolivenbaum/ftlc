cat > smash.c <<'E'
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <pthread.h>
__attribute__((noinline)) static void copy(const char *s) { char buf[16]; strcpy(buf, s); printf("%zu %c\n", strlen(buf), buf[0]); }
static void *thread(void *a) { copy("in a thread"); return a; }
int main(int argc, char **argv)
{
    pthread_t t;
    pthread_create(&t, 0, thread, 0);
    pthread_join(t, 0);
    if (argc == 2) copy("0123456789012345678901234567890123456789");
    if (argc == 3) { char *p = malloc(8); free(p); free(p); }
    fflush(stdout);
    return 0;
}
E
for o in "-fstack-protector" "-fstack-protector-strong -O0" "-fstack-protector-all" "-fhardened"; do
    try $o smash.c -o smash
    launch ./smash
    launch ./smash x
done
launch ./smash x y
