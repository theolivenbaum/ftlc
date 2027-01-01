// Runs a Mach-O program for ARM64 macOS on Linux, for the tests: maps its segments at a moved address, does what dyld does
// (rebase, bind), and stands in for the few functions of libSystem that the test programs call. Not an emulator of macOS.
//   aarch64-linux-gnu-gcc -O1 -static dotnet/tests/macho.c -o macho -lpthread && qemu-aarch64 ./macho PROGRAM ARGS...
#define _GNU_SOURCE
#include <errno.h>
#include <fcntl.h>
#include <pthread.h>
#include <sched.h>
#include <signal.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mman.h>
#include <sys/socket.h>
#include <sys/stat.h>
#include <sys/syscall.h>
#include <time.h>
#include <unistd.h>

static void die(const char* what) { fprintf(stderr, "macho: %s\n", what); _exit(99); }

static __thread long slots[8];
static __thread int darwin_errno;
static char* thread_pointer(void) { char* p; __asm__("mrs %0, tpidr_el0" : "=r"(p)); return p; }
static int* m_error(void) { return &darwin_errno; }
static long ret(long r) {
  if (r != -1) return r;
  switch (errno) {
    case EAGAIN: darwin_errno = 35; break;
    case ETIMEDOUT: darwin_errno = 60; break;
    case ENOSYS: darwin_errno = 78; break;
    default: darwin_errno = errno;
  }
  return -1;
}
static long m_read(int f, void* p, unsigned long n) { return ret(read(f, p, n)); }
static long m_write(int f, const void* p, unsigned long n) { return ret(write(f, p, n)); }
static long m_lseek(int f, long at, int how) { return ret(lseek(f, at, how)); }
static int m_isatty(int f) { return (int)ret(isatty(f) ? 1 : 0); }
static long m_mmap(void* at, unsigned long n, int prot, int flags, int fd, long off) {
  return ret((long)mmap(at, n, prot, (flags & 0x13) | (flags & 0x1000 ? MAP_ANONYMOUS : 0) | (flags & 0x40 ? MAP_NORESERVE : 0), fd, off));
}
static int m_munmap(void* p, unsigned long n) { return (int)ret(munmap(p, n)); }
static int m_madvise(void* p, unsigned long n, int advice) { return 0; }
static int m_clock_gettime(int id, struct timespec* t) {
  return (int)ret(clock_gettime(id == 0 ? CLOCK_REALTIME : id == 12 ? CLOCK_PROCESS_CPUTIME_ID : id == 16 ? CLOCK_THREAD_CPUTIME_ID : CLOCK_MONOTONIC, t));
}
static int m_ulock_wait(unsigned op, void* at, unsigned long value, unsigned us) {
  struct timespec t = {us / 1000000, us % 1000000 * 1000L};
  return (int)ret(syscall(SYS_futex, at, 128, (unsigned)value, us ? &t : 0, 0, 0));
}
static int m_ulock_wake(unsigned op, void* at, unsigned long value) { return (int)ret(syscall(SYS_futex, at, 129, op & 0x100 ? 0x7fffffff : 1, 0, 0, 0)); }

// Signals: macOS's numbers for Linux's 1 to 31.
static const signed char numbers[32] = {0, 1, 2, 3, 4, 5, 6, 10, 8, 9, 30, 11, 31, 13, 14, 15, 0, 20, 19, 17, 18, 21, 22, 16, 24, 25, 26, 27, 28, 23, 0, 12};
static int to_linux(int s) { for (int k = 1; k < 32; k++) if (numbers[k] == s) return k; return -1; }
static void mask_in(sigset_t* to, unsigned m) { sigemptyset(to); for (int k = 1; k < 32; k++) if (numbers[k] && m >> (numbers[k] - 1) & 1) sigaddset(to, k); }
static unsigned mask_out(const sigset_t* s) { unsigned m = 0; for (int k = 1; k < 32; k++) if (numbers[k] && sigismember(s, k) == 1) m |= 1u << (numbers[k] - 1); return m; }
struct action { long handler; unsigned mask; int flags; };
static struct action actions[32];
static void on_signal(int sig, siginfo_t* info, void* context) {
  long machine[102] = {0};
  struct { int on_stack; unsigned mask; void* sp; unsigned long size; int flags; void* link; unsigned long bytes; void* machine; } u = {.bytes = sizeof machine, .machine = machine};
  struct { int number, error, code, pid, uid, status; void* address; long value, band, pad[7]; } i = {numbers[sig], 0, 0x10001, getpid(), getuid()};
  int saved = darwin_errno;
  ((void (*)(int, void*, void*))actions[sig].handler)(numbers[sig], &i, &u);
  darwin_errno = saved;
}
static int m_sigaction(int sig, const struct action* a, struct action* old) {
  int n = to_linux(sig);
  if (n < 0) { darwin_errno = 22; return -1; }
  if (old) *old = actions[n];
  if (!a) return 0;
  actions[n] = *a;
  struct sigaction s = {.sa_flags = SA_SIGINFO | (a->flags & 1 ? SA_ONSTACK : 0) | (a->flags & 2 ? SA_RESTART : 0) | (a->flags & 4 ? SA_RESETHAND : 0) | (a->flags & 16 ? SA_NODEFER : 0)};
  if (a->handler == 0 || a->handler == 1) s.sa_flags &= ~SA_SIGINFO, s.sa_handler = a->handler ? SIG_IGN : SIG_DFL;
  else s.sa_sigaction = on_signal;
  mask_in(&s.sa_mask, a->mask);
  return (int)ret(sigaction(n, &s, 0));
}
struct stack { void* sp; unsigned long size; int flags; };
static int m_sigaltstack(const struct stack* s, struct stack* old) {
  stack_t a, o;
  if (s) a.ss_sp = s->sp, a.ss_size = s->size, a.ss_flags = s->flags & 4 ? SS_DISABLE : 0;
  if (sigaltstack(s ? &a : 0, &o)) return (int)ret(-1);
  if (old) old->sp = o.ss_sp, old->size = o.ss_size, old->flags = o.ss_flags & SS_DISABLE ? 4 : o.ss_flags;
  return 0;
}
static int m_sigmask(int how, const unsigned* m, unsigned* old) {
  sigset_t s, o;
  if (m) mask_in(&s, *m);
  int e = pthread_sigmask(how - 1, m ? &s : 0, &o);
  if (old) *old = mask_out(&o);
  return e;
}

// Threads. The program finds the value of its key at the system's thread pointer; that instruction is made to read Linux's.
static pthread_t main_thread;
static int m_key_create(unsigned long* key, void* f) { *key = (unsigned long)((char*)slots - thread_pointer()) / 8; return 0; }
static int m_setspecific(unsigned long key, const void* v) { ((const void**)thread_pointer())[key] = v; return 0; }
static __thread unsigned self_id;
static struct { unsigned id; pthread_t t; } ids[256];
static unsigned n_ids;
static unsigned m_mach_thread(long t) {
  if (!pthread_equal((pthread_t)t, pthread_self())) die("the id of another thread");
  if (!self_id) { unsigned k = __atomic_fetch_add(&n_ids, 1, __ATOMIC_SEQ_CST) % 256; ids[k].t = pthread_self(); ids[k].id = self_id = (unsigned)gettid(); }
  return self_id;
}
static long m_from_mach(unsigned id) { for (int k = 0; k < 256; k++) if (ids[k].id == id) return (long)ids[k].t; return 0; }
static int m_main_np(void) { return pthread_equal(pthread_self(), main_thread); }
static long m_main_thread(void) { return (long)main_thread; }
static int m_kill(long t, int sig) { return pthread_kill((pthread_t)t, sig ? to_linux(sig) : 0); }
static int m_attr_init(long* a) { a[0] = a[1] = 0; return 0; }
static int m_attr_detach(long* a, int how) { a[0] = how == 2; return 0; }
static int m_attr_size(long* a, unsigned long n) { a[1] = (long)n; return 0; }
static int m_create(long* t, const long* a, long f, void* arg) {
  pthread_attr_t x;
  pthread_attr_init(&x);
  if (a[0]) pthread_attr_setdetachstate(&x, PTHREAD_CREATE_DETACHED);
  if (a[1]) pthread_attr_setstacksize(&x, a[1] < 1 << 18 ? 1 << 18 : (unsigned long)a[1]);
  return pthread_create((pthread_t*)t, &x, (void* (*)(void*))f, arg);
}

static uint64_t uleb(const uint8_t** p) {
  uint64_t v = 0;
  for (int s = 0;; s += 7) { uint8_t b = *(*p)++; v |= (uint64_t)(b & 127) << s; if (b < 128) return v; }
}

// dlsym finds what the program exports, in its tree of names.
static const uint8_t* exports;
static char* image;
static void m_icache(char* p, unsigned long n) { __builtin___clear_cache(p, p + n); }
static void* m_dlopen(const char* name, int mode) { return image; }
static void* m_dlsym(void* handle, const char* name) {
  if (!exports) return 0;
  char full[256];
  snprintf(full, sizeof full, "_%s", name);
  const uint8_t* p = exports;
  for (const char* n = full;;) {
    uint64_t size = uleb(&p);
    if (!*n) { if (!size) return 0; if (uleb(&p)) die("export flags"); return image + uleb(&p); }
    p += size;
    int k = *p++;
    for (; k; k--) {
      const char* edge = (const char*)p;
      p += strlen(edge) + 1;
      uint64_t next = uleb(&p);
      if (!strncmp(n, edge, strlen(edge))) { n += strlen(edge), p = exports + next; break; }
    }
    if (!k) return 0;
  }
}

// Sockets between two ends of the program, with files passed along; files by name.
struct message { void* name; unsigned namelen; void* iov; int iovlen; void* control; unsigned controllen; int flags; };
static int m_socketpair(int family, int type, int protocol, int* s) { if (family != 1) die("a family of sockets"); return (int)ret(socketpair(AF_UNIX, type, protocol, s)); }
static long m_sendmsg(int f, const struct message* m, int flags) {
  _Alignas(8) char c[256];
  struct msghdr h = {.msg_iov = m->iov, .msg_iovlen = (size_t)m->iovlen};
  if (m->name || flags) die("sendmsg with an address or flags");
  if (m->controllen) {
    const unsigned* w = m->control;         // the length, SOL_SOCKET, SCM_RIGHTS; the data 12 bytes on
    if (w[0] > 200 || w[0] != m->controllen || w[1] != 0xffff || w[2] != 1) { darwin_errno = 22; return -1; }
    h.msg_control = c, h.msg_controllen = CMSG_SPACE(w[0] - 12);
    struct cmsghdr* g = CMSG_FIRSTHDR(&h);
    g->cmsg_level = SOL_SOCKET, g->cmsg_type = SCM_RIGHTS, g->cmsg_len = CMSG_LEN(w[0] - 12);
    memcpy(CMSG_DATA(g), w + 3, w[0] - 12);
  }
  return ret(sendmsg(f, &h, 0));
}
static long m_recvmsg(int f, struct message* m, int flags) {
  _Alignas(8) char c[256];
  struct msghdr h = {.msg_iov = m->iov, .msg_iovlen = (size_t)m->iovlen, .msg_control = c, .msg_controllen = m->control ? sizeof c : 0};
  if (flags) die("recvmsg with flags");
  long r = recvmsg(f, &h, 0);
  if (r < 0) return ret(r);
  struct cmsghdr* g = CMSG_FIRSTHDR(&h);
  unsigned n = g ? 12 + (unsigned)(g->cmsg_len - CMSG_LEN(0)) : 0;
  if (n > m->controllen) die("recvmsg without room for what came");
  if (n) { unsigned w[3] = {n, 0xffff, 1}; memcpy(m->control, w, 12); memcpy((char*)m->control + 12, CMSG_DATA(g), n - 12); }
  m->controllen = n, m->flags = 0;
  return r;
}
static int m_pipe(int* f) { return (int)ret(pipe(f)); }
static int m_mkfifo(const char* name, unsigned short mode) { return (int)ret(mkfifo(name, mode)); }
static int m_unlinkat(int d, const char* name, int flags) { return (int)ret(unlinkat(d == -2 ? AT_FDCWD : d, name, flags & 0x80 ? AT_REMOVEDIR : 0)); }
struct file { int dev; unsigned short mode, links; unsigned long ino; unsigned uid, gid; int rdev; long times[8]; long size, blocks; int block; unsigned flags, gen; int spare; long more[2]; };
static int m_fstatat(int d, const char* name, struct file* to, int flags) {
  struct stat s;
  if (fstatat(d == -2 ? AT_FDCWD : d, name, &s, flags & 0x20 ? AT_SYMLINK_NOFOLLOW : 0)) return (int)ret(-1);
  *to = (struct file){.dev = (int)s.st_dev, .mode = (unsigned short)s.st_mode, .links = (unsigned short)s.st_nlink, .ino = s.st_ino, .uid = s.st_uid, .gid = s.st_gid,
    .times = {s.st_atim.tv_sec, s.st_atim.tv_nsec, s.st_mtim.tv_sec, s.st_mtim.tv_nsec, s.st_ctim.tv_sec, s.st_ctim.tv_nsec}, .size = s.st_size, .blocks = s.st_blocks, .block = s.st_blksize};
  return 0;
}

static const struct { const char* name; void* f; } library[] = {
  {"_socketpair", m_socketpair}, {"_sendmsg", m_sendmsg}, {"_recvmsg", m_recvmsg}, {"_pipe", m_pipe}, {"_mkfifo", m_mkfifo}, {"_unlinkat", m_unlinkat}, {"_fstatat", m_fstatat},
  {"_abs", abs}, {"_sys_icache_invalidate", m_icache}, {"_dlopen", m_dlopen}, {"_dlsym", m_dlsym}, {"_qsort", qsort}, {"___error", m_error}, {"___ulock_wait", m_ulock_wait}, {"___ulock_wake", m_ulock_wake}, {"__exit", _exit}, {"_clock_gettime", m_clock_gettime},
  {"_getpid", getpid}, {"_isatty", m_isatty}, {"_lseek", m_lseek}, {"_madvise", m_madvise}, {"_mmap", m_mmap}, {"_munmap", m_munmap},
  {"_pthread_attr_destroy", m_attr_init}, {"_pthread_attr_init", m_attr_init}, {"_pthread_attr_setdetachstate", m_attr_detach},
  {"_pthread_attr_setstacksize", m_attr_size}, {"_pthread_create", m_create}, {"_pthread_exit", pthread_exit},
  {"_pthread_from_mach_thread_np", m_from_mach}, {"_pthread_key_create", m_key_create}, {"_pthread_kill", m_kill},
  {"_pthread_mach_thread_np", m_mach_thread}, {"_pthread_main_np", m_main_np}, {"_pthread_main_thread_np", m_main_thread},
  {"_pthread_self", pthread_self}, {"_pthread_setspecific", m_setspecific}, {"_pthread_sigmask", m_sigmask}, {"_read", m_read},
  {"_sched_yield", sched_yield}, {"_sigaction", m_sigaction}, {"_sigaltstack", m_sigaltstack}, {"_write", m_write},
};
static void missing(void) { die("the program called a function of libSystem that this loader does not have"); }

int main(int argc, char** argv, char** envp) {
  if (argc < 2) die("no program given");
  int fd = open(argv[1], O_RDONLY);
  struct stat st;
  if (fd < 0 || fstat(fd, &st)) die("cannot open the program");
  uint8_t* file = mmap(0, (size_t)st.st_size, PROT_READ, MAP_PRIVATE, fd, 0);
  uint32_t* h = (uint32_t*)file;
  if (h[0] != 0xfeedfacf || h[1] != 0x0100000c || h[3] != 2) die("not a Mach-O program for ARM64");
  const int64_t slide = 0x7654000;
  struct { uint64_t at, size; uint32_t prot; } seg[16];
  int n = 0;
  uint32_t *info = 0, *entry = 0, *sign = 0;
  uint8_t* c = file + 32;
  for (uint32_t k = 0; k < h[4]; k++) {
    uint32_t* w = (uint32_t*)c;
    if (w[0] == 0x19) {
      uint64_t* q = (uint64_t*)(c + 24);
      seg[n].at = q[0] + (uint64_t)slide, seg[n].size = q[1], seg[n].prot = w[15];
      if (n++ && q[1]) {
        if ((q[0] | q[2]) % 0x4000) die("a segment is not on a page");
        if (mmap((void*)(q[0] + slide), q[1], PROT_READ | PROT_WRITE, MAP_PRIVATE | MAP_ANONYMOUS | MAP_FIXED_NOREPLACE, -1, 0) == MAP_FAILED) die("cannot map a segment");
        if (q[2] + q[3] > (uint64_t)st.st_size) die("a segment ends after the file");
        memcpy((void*)(q[0] + slide), file + q[2], q[3]);
      }
    } else if (w[0] == 0x80000022) info = w;
    else if (w[0] == 0x80000028) entry = w;
    else if (w[0] == 0x1d) sign = w;
    c += w[1];
  }
  if (c != file + 32 + h[5] || !info || !entry || !sign) die("the load commands are damaged");
  if (sign[2] + sign[3] != (uint64_t)st.st_size) die("the signature is not at the end");

  const uint8_t *p = file + info[2], *end = p + info[3];
  uint64_t at = 0;
  for (int done = 0; !done && p < end;) {
    uint8_t op = *p & 0xf0, imm = *p++ & 15;
    if (op == 0) done = 1;
    else if (op == 0x10) { if (imm != 1) die("rebase type"); }
    else if (op == 0x20) at = seg[imm].at + uleb(&p);
    else if (op == 0x60) for (uint64_t k = uleb(&p); k; k--, at += 8) *(int64_t*)at += slide;
    else die("rebase opcode");
  }
  p = file + info[4], end = p + info[5];
  const char* name = "";
  for (int done = 0; !done && p < end;) {
    uint8_t op = *p & 0xf0, imm = *p++ & 15;
    if (op == 0) done = 1;
    else if (op == 0x10) { if (imm != 1) die("library ordinal"); }
    else if (op == 0x20) { if (uleb(&p) != 1) die("library ordinal"); }
    else if (op == 0x40) name = (const char*)p, p += strlen(name) + 1;
    else if (op == 0x50) { if (imm != 1) die("bind type"); }
    else if (op == 0x70) at = seg[imm].at + uleb(&p);
    else if (op == 0x90) {
      void* f = missing;
      for (size_t k = 0; k < sizeof library / sizeof *library; k++) if (!strcmp(library[k].name, name)) f = library[k].f;
      *(void**)at = f, at += 8;
    } else die("bind opcode");
  }
  for (int k = 1; k < n; k++) {
    if (seg[k].prot & 4) for (uint32_t* w = (uint32_t*)seg[k].at; w < (uint32_t*)(seg[k].at + seg[k].size); w++) if ((*w & ~31u) == 0xd53bd060) *w &= ~32u;
    if (seg[k].size) mprotect((void*)seg[k].at, seg[k].size, (int)seg[k].prot & 7);
    __builtin___clear_cache((char*)seg[k].at, (char*)seg[k].at + seg[k].size);
  }
  if (info[11]) exports = file + info[10];
  image = (char*)seg[1].at;
  main_thread = pthread_self();
  ((void (*)(int, char**, char**))(seg[1].at + entry[2]))(argc - 1, argv + 1, envp);
  die("the entry returned");
}
