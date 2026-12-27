namespace Ftlc.Front;

/// <summary>Functions that a system cannot have, and why: for the error that a use of one gives.</summary>
public static class AbsentFunctions
{
    private static readonly (string What, string Names)[] Wasi =
    [
        ("it has no processes",
            " fork vfork execve execv execvp execvpe execl execlp execle fexecve waitpid wait wait3 wait4 waitid system popen pclose"
            + " posix_spawn posix_spawnp __ftl_spawn daemon setsid setpgid getpgid getsid pidfd_open "),
        ("it cannot duplicate descriptors or lock files", " dup dup2 dup3 flock "),
        ("it has no pipes or sockets",
            " pipe pipe2 mkfifo socket socketpair bind listen accept accept4 connect shutdown sockatmark sendto recvfrom sendmsg recvmsg"
            + " sendmmsg recvmmsg setsockopt getsockopt getsockname getpeername "),
        ("it cannot wait for descriptors or events",
            " poll ppoll select pselect epoll_create epoll_create1 epoll_ctl epoll_wait epoll_pwait eventfd timerfd_create timerfd_settime"
            + " timerfd_gettime inotify_init inotify_init1 inotify_add_watch inotify_rm_watch signalfd "),
        ("no signal arrives from outside the program",
            " sigsuspend sigwait sigwaitinfo sigtimedwait pause alarm ualarm setitimer getitimer timer_create timer_settime timer_gettime"
            + " timer_getoverrun timer_delete sigaltstack killpg "),
        ("it has no shared memory or messages",
            " shm_open shm_unlink shmget shmat shmdt shmctl semget semop semctl msgget msgsnd msgrcv msgctl mq_open mq_close mq_unlink"
            + " mq_send mq_receive mq_timedsend mq_timedreceive mq_notify mq_getattr mq_setattr mincore "),
        ("it has no system calls", " syscall "),
        ("it has no users, groups or terminals",
            " setuid setgid seteuid setegid setreuid setregid setgroups initgroups chroot tcgetpgrp tcsetpgrp ttyname ttyname_r"
            + " sethostname setdomainname "),
    ];

    /// <summary>The message for a function without a definition.</summary>
    public static string Message(string name)
    {
        if (Target.Current.Os == Os.Wasi && Array.Find(Wasi, g => g.Names.Contains($" {name} ", StringComparison.Ordinal)).What is { } what)
            return $"FTLC does not support '{name}' on {Target.Current.Name}: {what}";
        return $"undefined function '{name}'";
    }
}
