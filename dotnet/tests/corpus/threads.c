// Threads, mutexes, thread-local variables, condition variables.
#include "common.h"
#include <pthread.h>
#include <stdatomic.h>
static pthread_mutex_t mu = PTHREAD_MUTEX_INITIALIZER; static pthread_cond_t cv = PTHREAD_COND_INITIALIZER; static long total; static atomic_long at; static _Thread_local int tl = 5; static _Thread_local char buf[100]; static int turn; static pthread_barrier_t bar;
static void* work(void* p) { int id = (int)(long)p; tl += id; for (int i = 0; i < 20000; i++) { atomic_fetch_add(&at, id); pthread_mutex_lock(&mu); total += id; pthread_mutex_unlock(&mu); tl++; } memset(buf, id, sizeof buf); pthread_barrier_wait(&bar); pthread_mutex_lock(&mu); while (turn != id) pthread_cond_wait(&cv, &mu); printf("%d %d %d\n", id, tl, buf[99]); turn++; pthread_cond_broadcast(&cv); pthread_mutex_unlock(&mu); return (void*)(long)(id * id); }
int main(void) { pthread_t t[8]; pthread_barrier_init(&bar, 0, 8); for (long i = 0; i < 8; i++) if (pthread_create(&t[i], 0, work, (void*)i)) return 1; long s = 0; for (int i = 0; i < 8; i++) { void* r; pthread_join(t[i], &r); s += (long)r; } printf("%ld %ld %ld %d %d\n", total, (long)at, s, tl, buf[0]); return 0; }
