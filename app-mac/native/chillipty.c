// Chilli's helper for macOS, used by MacNative.cs: pseudo terminals and their programs, facts about processes, folders and
// the computer, and keeping the computer awake.
// .NET must not fork (its other threads would be missing in the child), so fork and exec happen here, in C, and only
// async-signal-safe calls are made between them.
#include <IOKit/IOKitLib.h>
#include <IOKit/ps/IOPSKeys.h>
#include <IOKit/ps/IOPowerSources.h>
#include <IOKit/pwr_mgt/IOPMLib.h>
#include <errno.h>
#include <fcntl.h>
#include <libproc.h>
#include <mach/mach.h>
#include <mach/mach_time.h>
#include <pthread.h>
#include <signal.h>
#include <spawn.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <sys/attr.h>
#include <sys/ioctl.h>
#include <sys/mount.h>
#include <sys/proc_info.h>
#include <sys/resource.h>
#include <sys/socket.h>
#include <sys/stat.h>
#include <sys/sysctl.h>
#include <sys/un.h>
#include <sys/wait.h>
#include <termios.h>
#include <unistd.h>
#include <util.h>

extern char **environ;

#define API __attribute__((visibility("default")))

// Starts path with argv/envp in cwd on a new pseudo terminal. errfd >= 0: the child's stderr goes there instead.
// Returns the child's pid and the master end, or -errno (also when the program could not be started).
API int chilli_pty_spawn(const char *path, char *const argv[], char *const envp[], const char *cwd,
                         int cols, int rows, int errfd, int *master)
{
    int m = -1, s = -1, ep[2] = {-1, -1};
    struct winsize ws = {(unsigned short)rows, (unsigned short)cols, 0, 0};
    struct termios t;
    memset(&t, 0, sizeof t);
    t.c_iflag = BRKINT | ICRNL | IXON | IXANY | IMAXBEL | IUTF8;
    t.c_oflag = OPOST | ONLCR;
    t.c_cflag = CREAD | CS8 | HUPCL;
    t.c_lflag = ECHO | ECHOE | ECHOK | ECHOKE | ECHOCTL | ISIG | ICANON | IEXTEN;
    static const cc_t cc[NCCS] = {
        [VEOF] = 4, [VEOL] = 0xff, [VEOL2] = 0xff, [VERASE] = 0x7f, [VWERASE] = 23, [VKILL] = 21, [VREPRINT] = 18,
        [VINTR] = 3, [VQUIT] = 28, [VSUSP] = 26, [VDSUSP] = 25, [VSTART] = 17, [VSTOP] = 19, [VLNEXT] = 22,
        [VDISCARD] = 15, [VMIN] = 1, [VTIME] = 0, [VSTATUS] = 20};
    memcpy(t.c_cc, cc, sizeof cc);
    cfsetispeed(&t, B38400);
    cfsetospeed(&t, B38400);
    if (openpty(&m, &s, NULL, &t, &ws) != 0) return -errno;
    if (pipe(ep) != 0) { int e = errno; close(m); close(s); return -e; }
    fcntl(m, F_SETFD, FD_CLOEXEC);
    fcntl(ep[0], F_SETFD, FD_CLOEXEC);
    fcntl(ep[1], F_SETFD, FD_CLOEXEC);
    int maxfd = getdtablesize();
    if (maxfd > 10240) maxfd = 10240;

    sigset_t all, old;
    sigfillset(&all);
    pthread_sigmask(SIG_SETMASK, &all, &old);
    pid_t pid = fork();
    if (pid == 0) {
        // .NET ignores SIGPIPE and others; shells must not inherit that
        for (int i = 1; i < NSIG; i++) signal(i, SIG_DFL);
        sigset_t none;
        sigemptyset(&none);
        sigprocmask(SIG_SETMASK, &none, NULL);
        setsid();
        ioctl(s, TIOCSCTTY, 0);
        int err = errfd >= 0 ? errfd : s;
        dup2(s, 0);
        dup2(s, 1);
        dup2(err, 2);
        // no open file of Chilli gets into a shell
        for (int fd = 3; fd < maxfd; fd++) if (fd != ep[1]) close(fd);
        int e = 0;
        if (cwd && *cwd && chdir(cwd) != 0) e = errno;
        if (!e) { execve(path, argv, envp); e = errno; }
        while (write(ep[1], &e, sizeof e) < 0 && errno == EINTR) {}
        _exit(127);
    }
    int ferr = errno;
    pthread_sigmask(SIG_SETMASK, &old, NULL);
    close(s);
    close(ep[1]);
    if (pid < 0) { close(ep[0]); close(m); return -ferr; }
    int e = 0;
    ssize_t n;
    while ((n = read(ep[0], &e, sizeof e)) < 0 && errno == EINTR) {}
    close(ep[0]);
    if (n == (ssize_t)sizeof e) { close(m); while (waitpid(pid, NULL, 0) < 0 && errno == EINTR) {} return -e; }
    *master = m;
    return pid;
}

API int chilli_pty_resize(int master, int cols, int rows)
{
    struct winsize ws = {(unsigned short)rows, (unsigned short)cols, 0, 0};
    return ioctl(master, TIOCSWINSZ, &ws) == 0 ? 0 : -errno;
}

// Waits for the child. 0..255 = exit code, 128 + n = ended by signal n.
API int chilli_wait(int pid)
{
    int st;
    while (waitpid(pid, &st, 0) < 0) if (errno != EINTR) return -errno;
    return WIFEXITED(st) ? WEXITSTATUS(st) : WIFSIGNALED(st) ? 128 + WTERMSIG(st) : -1;
}

// Parent, user id and start time (microseconds) of a process; 0 = found.
API int chilli_proc(int pid, int *ppid, int *uid, int64_t *start)
{
    struct proc_bsdinfo b;
    if (proc_pidinfo(pid, PROC_PIDTBSDINFO, 0, &b, sizeof b) != (int)sizeof b) return -1;
    *ppid = (int)b.pbi_ppid;
    *uid = (int)b.pbi_uid;
    *start = (int64_t)b.pbi_start_tvsec * 1000000 + (int64_t)b.pbi_start_tvusec;
    return 0;
}

// The memory a process really owns, as Activity Monitor shows it; 0 = not readable.
API int64_t chilli_footprint(int pid)
{
    struct rusage_info_v2 r;
    return proc_pid_rusage(pid, RUSAGE_INFO_V2, (rusage_info_t *)&r) == 0 ? (int64_t)r.ri_phys_footprint : 0;
}

// Who is on the other end of a local socket.
API int chilli_peer(int fd, int *pid, int *uid)
{
    pid_t p = 0;
    uid_t u = (uid_t)-1;
    gid_t g;
    socklen_t n = sizeof p;
    if (getsockopt(fd, SOL_LOCAL, LOCAL_PEERPID, &p, &n) != 0 || p <= 0) return -1;
    if (getpeereid(fd, &u, &g) != 0) return -1;
    *pid = (int)p;
    *uid = (int)u;
    return 0;
}

// The program file of a process; returns its length, 0 = not readable.
API int chilli_path(int pid, char *buf, int cap)
{
    int n = proc_pidpath(pid, buf, (uint32_t)cap);
    return n > 0 ? n : 0;
}

// ---- Process list ----
// The same layout as MacNative.Proc.
struct chilli_p {
    int32_t pid, ppid, sid;
    char name[64];
};

API int chilli_procs(struct chilli_p *out, int cap)
{
    int bytes = proc_listallpids(NULL, 0), n = 0;
    if (bytes <= 0) return 0;
    int room = bytes + 256;
    pid_t *ids = malloc((size_t)room * sizeof *ids);
    if (!ids) return 0;
    int got = proc_listallpids(ids, room * (int)sizeof *ids);
    for (int i = 0; i < got && n < cap; i++) {
        struct proc_bsdinfo b;
        if (ids[i] <= 0 || proc_pidinfo(ids[i], PROC_PIDTBSDINFO, 0, &b, sizeof b) != (int)sizeof b) continue;
        out[n].pid = ids[i];
        out[n].ppid = (int)b.pbi_ppid;
        out[n].sid = getsid(ids[i]);
        strlcpy(out[n].name, b.pbi_name[0] ? b.pbi_name : b.pbi_comm, sizeof out[n].name);
        n++;
    }
    free(ids);
    return n;
}

// The .jsonl files this process has open, one path per line; the bytes written, 0 = none or the process cannot be read,
// -1 = there are more than fit, so the list would not be whole. A path with a line break is left out.
API int chilli_open_records(int pid, char *out, int cap)
{
    int bytes = proc_pidinfo(pid, PROC_PIDLISTFDS, 0, NULL, 0), used = 0;
    if (bytes <= 0)
        return 0;
    int size = bytes + 64 * (int)sizeof(struct proc_fdinfo); // room for files opened in between
    struct proc_fdinfo *fds = malloc(size);
    if (!fds)
        return 0;
    bytes = proc_pidinfo(pid, PROC_PIDLISTFDS, 0, fds, size);
    if (bytes >= size)
    {
        free(fds);
        return -1;
    }
    for (int i = 0; i < bytes / (int)sizeof *fds; i++)
    {
        struct vnode_fdinfowithpath v;
        if (fds[i].proc_fdtype != PROX_FDTYPE_VNODE
            || proc_pidfdinfo(pid, fds[i].proc_fd, PROC_PIDFDVNODEPATHINFO, &v, sizeof v) != sizeof v)
            continue;
        const char *path = v.pvip.vip_path;
        int len = (int)strnlen(path, sizeof v.pvip.vip_path);
        if (len < 6 || strcmp(path + len - 6, ".jsonl") || memchr(path, '\n', len))
            continue;
        if (used + len + 1 > cap)
        {
            free(fds);
            return -1;
        }
        memcpy(out + used, path, len);
        used += len;
        out[used++] = '\n';
    }
    free(fds);
    return used;
}

// Every process and its parent, also of other users. parent -1 = it is there but cannot be read. Returns how many there
// are, -1 = the processes could not be listed or do not fit.
API int chilli_parents(int *pids, int *parents, int cap)
{
    int bytes = proc_listallpids(NULL, 0), n = 0;
    if (bytes <= 0) return -1;
    int room = bytes + 256;
    pid_t *ids = malloc((size_t)room * sizeof *ids);
    if (!ids) return -1;
    int got = proc_listallpids(ids, room * (int)sizeof *ids);
    for (int i = 0; i < got; i++) {
        struct proc_bsdshortinfo b;
        int parent = -1;
        if (ids[i] <= 0) continue;
        errno = 0;
        if (proc_pidinfo(ids[i], PROC_PIDT_SHORTBSDINFO, 0, &b, sizeof b) == (int)sizeof b) parent = (int)b.pbsi_ppid;
        else if (errno == ESRCH) continue; // it has just ended
        if (n == cap) { free(ids); return -1; }
        pids[n] = ids[i];
        parents[n] = parent;
        n++;
    }
    free(ids);
    return got > 0 ? n : -1;
}

// Sends a signal to every process of the terminal session of a shell. Returns how many there were; sig 0 only counts.
API int chilli_kill_session(int sid, int sig)
{
    if (sid <= 1 || sid == getsid(0)) return 0;
    int n = proc_listallpids(NULL, 0), k = 0;
    if (n <= 0) return 0;
    int room = n + 256;
    pid_t *ids = malloc((size_t)room * sizeof *ids);
    if (!ids) return 0;
    int got = proc_listallpids(ids, room * (int)sizeof *ids);
    for (int i = 0; i < got; i++)
        if (ids[i] > 1 && ids[i] != getpid() && getsid(ids[i]) == sid) {
            k++;
            if (sig) {
                kill(ids[i], sig);
                if (sig == SIGHUP) kill(ids[i], SIGCONT);
            }
        }
    free(ids);
    return k;
}

// ---- Keep awake, power source ----
// screen: the display stays on too
API unsigned chilli_awake(const char *why, int screen)
{
    IOPMAssertionID id = 0;
    CFStringRef s = CFStringCreateWithCString(NULL, why, kCFStringEncodingUTF8);
    IOReturn r = IOPMAssertionCreateWithName(screen ? kIOPMAssertionTypePreventUserIdleDisplaySleep : kIOPMAssertionTypePreventUserIdleSystemSleep,
                                             kIOPMAssertionLevelOn, s, &id);
    CFRelease(s);
    return r == kIOReturnSuccess ? id : 0;
}

API int chilli_awake_end(unsigned id)
{
    return IOPMAssertionRelease(id) == kIOReturnSuccess ? 0 : -1;
}

API int chilli_plugged(void)
{
    CFTypeRef i = IOPSCopyPowerSourcesInfo();
    if (!i) return 0;
    CFStringRef t = IOPSGetProvidingPowerSourceType(i);
    int on = t && CFStringCompare(t, CFSTR(kIOPMACPowerKey), 0) == kCFCompareEqualTo;
    CFRelease(i);
    return on;
}

// ---- Session host ----
// Starts it in its own session, without a terminal and without the open files of the window.
API int chilli_detach(const char *path, const char *arg, const char *more)
{
    posix_spawnattr_t a;
    posix_spawn_file_actions_t f;
    pid_t pid = 0;
    sigset_t none, all;
    posix_spawnattr_init(&a);
    posix_spawn_file_actions_init(&f);
    sigemptyset(&none);
    sigfillset(&all);
    posix_spawnattr_setsigmask(&a, &none);
    posix_spawnattr_setsigdefault(&a, &all);
    posix_spawnattr_setflags(&a, POSIX_SPAWN_SETSID | POSIX_SPAWN_CLOEXEC_DEFAULT | POSIX_SPAWN_SETSIGMASK | POSIX_SPAWN_SETSIGDEF);
    posix_spawn_file_actions_addopen(&f, 0, "/dev/null", O_RDONLY, 0);
    posix_spawn_file_actions_addopen(&f, 1, "/dev/null", O_WRONLY, 0);
    posix_spawn_file_actions_addopen(&f, 2, "/dev/null", O_WRONLY, 0);
    char *const argv[] = { (char *)path, (char *)arg, (char *)more, NULL };
    int r = posix_spawn(&pid, path, &f, &a, argv, environ);
    posix_spawn_file_actions_destroy(&f);
    posix_spawnattr_destroy(&a);
    return r == 0 ? pid : -r;
}

// ---- Start words of a process, free memory ----
// The words, each ended by a zero byte, without the environment. Returns their length, -1 = not readable.
API int chilli_args(int pid, char *out, int cap)
{
    int mib[3] = { CTL_KERN, KERN_PROCARGS2, pid };
    size_t n = 0;
    int argc;
    if (sysctl(mib, 3, NULL, &n, NULL, 0) != 0 || n < sizeof argc) return -1;
    char *b = malloc(n);
    if (!b) return -1;
    if (sysctl(mib, 3, b, &n, NULL, 0) != 0 || n < sizeof argc) { free(b); return -1; }
    memcpy(&argc, b, sizeof argc);
    // the number of words, the path of the program, zero bytes, then the words
    size_t i = sizeof argc;
    while (i < n && b[i]) i++;
    while (i < n && !b[i]) i++;
    size_t s = i;
    int k = 0;
    while (i < n && k < argc) { if (!b[i]) k++; i++; }
    int len = (int)(i - s);
    if (k < argc || len > cap) { free(b); return -1; }
    memcpy(out, b + s, (size_t)len);
    free(b);
    return len;
}

// Bytes of memory that new programs can use; -1 = not known.
API int64_t chilli_free(void)
{
    vm_statistics64_data_t v;
    mach_msg_type_number_t c = HOST_VM_INFO64_COUNT;
    mach_port_t h = mach_host_self();
    kern_return_t r = host_statistics64(h, HOST_VM_INFO64, (host_info64_t)&v, &c);
    mach_port_deallocate(mach_task_self(), h);
    return r == KERN_SUCCESS ? ((int64_t)v.free_count + v.inactive_count + v.purgeable_count) * (int64_t)vm_page_size : -1;
}

// ---- Folders ----
// The real path of a folder and what makes it this one folder: the id of the disk, the file number and its birth time.
// Returns the length of the path, -1 = cannot be told, -2 = the folder is on another computer.
API int chilli_final(const char *dir, char *out, int cap, unsigned char *volume, unsigned long long *inode, long long *born)
{
    char p[MAXPATHLEN];
    struct stat st;
    struct statfs fs;
    int fd = open(dir, O_RDONLY | O_DIRECTORY | O_CLOEXEC | O_NONBLOCK);
    if (fd < 0) return -1;
    int bad = fstat(fd, &st) || fstatfs(fd, &fs) || fcntl(fd, F_GETPATH, p) == -1;
    close(fd);
    if (bad) return -1;
    if (!(fs.f_flags & MNT_LOCAL)) return -2;
    struct attrlist al;
    memset(&al, 0, sizeof al);
    al.bitmapcount = ATTR_BIT_MAP_COUNT;
    al.volattr = ATTR_VOL_INFO | ATTR_VOL_UUID;
    struct {
        unsigned int len;
        unsigned char id[16];
    } __attribute__((packed)) r;
    memset(&r, 0, sizeof r);
    if (getattrlist(fs.f_mntonname, &al, &r, sizeof r, 0) || r.len < sizeof r) return -1;
    size_t n = strlen(p);
    if ((int)n >= cap) return -1;
    memcpy(out, p, n + 1);
    memcpy(volume, r.id, 16);
    *inode = st.st_ino;
    *born = (long long)st.st_birthtimespec.tv_sec * 1000000000LL + st.st_birthtimespec.tv_nsec;
    return (int)n;
}

// ---- The computer, for the system panel and chilli-cli (app/SystemReader.cs) ----
// Ticks of all processor cores since the start: busy and total. 0 = read.
API int chilli_cpu(int64_t *busy, int64_t *total)
{
    host_cpu_load_info_data_t v;
    mach_msg_type_number_t c = HOST_CPU_LOAD_INFO_COUNT;
    mach_port_t h = mach_host_self();
    kern_return_t r = host_statistics(h, HOST_CPU_LOAD_INFO, (host_info_t)&v, &c);
    mach_port_deallocate(mach_task_self(), h);
    if (r != KERN_SUCCESS) return -1;
    *busy = (int64_t)v.cpu_ticks[CPU_STATE_USER] + v.cpu_ticks[CPU_STATE_SYSTEM] + v.cpu_ticks[CPU_STATE_NICE];
    *total = *busy + v.cpu_ticks[CPU_STATE_IDLE];
    return 0;
}

// Bytes of the four parts that Activity Monitor's "Memory Used" is made of: app (internal), purgeable, wired, compressed.
API int chilli_vm(int64_t out[4])
{
    vm_statistics64_data_t v;
    mach_msg_type_number_t c = HOST_VM_INFO64_COUNT;
    mach_port_t h = mach_host_self();
    kern_return_t r = host_statistics64(h, HOST_VM_INFO64, (host_info64_t)&v, &c);
    mach_port_deallocate(mach_task_self(), h);
    if (r != KERN_SUCCESS) return -1;
    out[0] = (int64_t)v.internal_page_count * (int64_t)vm_page_size;
    out[1] = (int64_t)v.purgeable_count * (int64_t)vm_page_size;
    out[2] = (int64_t)v.wire_count * (int64_t)vm_page_size;
    out[3] = (int64_t)v.compressor_page_count * (int64_t)vm_page_size;
    return 0;
}

// A number the system keeps under a name (hw.memsize, the memory pressure level ...); -1 = not there.
API int64_t chilli_number(const char *name)
{
    int64_t v = 0;
    size_t n = sizeof v;
    if (sysctlbyname(name, &v, &n, NULL, 0) != 0) return -1;
    if (n == sizeof(int32_t)) return *(int32_t *)&v;
    return n == sizeof v ? v : -1;
}

// A text the system keeps under a name; returns its length, 0 = not there.
API int chilli_text(const char *name, char *out, int cap)
{
    size_t n = (size_t)cap;
    if (cap <= 0 || sysctlbyname(name, out, &n, NULL, 0) != 0 || n == 0) return 0;
    out[cap - 1] = 0;
    return (int)strlen(out);
}

API int chilli_swap(int64_t *used, int64_t *total)
{
    struct xsw_usage u;
    size_t n = sizeof u;
    if (sysctlbyname("vm.swapusage", &u, &n, NULL, 0) != 0) return -1;
    *used = (int64_t)u.xsu_used;
    *total = (int64_t)u.xsu_total;
    return 0;
}

// Seconds since the computer started; -1 = not known.
API int64_t chilli_uptime(void)
{
    struct timeval t;
    size_t n = sizeof t;
    if (sysctlbyname("kern.boottime", &t, &n, NULL, 0) != 0) return -1;
    return (int64_t)(time(NULL) - t.tv_sec);
}

// Processor time a process has used in all, in nanoseconds, and when it started (microseconds since 1970); 0 = read.
API int chilli_usage(int pid, int64_t *cpu, int64_t *start)
{
    struct rusage_info_v2 r;
    struct proc_bsdinfo b;
    mach_timebase_info_data_t base;
    if (proc_pid_rusage(pid, RUSAGE_INFO_V2, (rusage_info_t *)&r) != 0) return -1;
    if (proc_pidinfo(pid, PROC_PIDTBSDINFO, 0, &b, sizeof b) != (int)sizeof b) return -1;
    if (mach_timebase_info(&base) != KERN_SUCCESS || base.denom == 0) return -1;
    // the times are in the ticks of the machine's clock, which are not nanoseconds on Apple silicon
    *cpu = (int64_t)((__uint128_t)(r.ri_user_time + r.ri_system_time) * base.numer / base.denom);
    *start = (int64_t)b.pbi_start_tvsec * 1000000 + (int64_t)b.pbi_start_tvusec;
    return 0;
}

// The same layout as MacNative.Disk.
struct chilli_disk {
    int64_t total, free;
    char mount[1024];
};

// The disks of this computer that Finder would show. The list is what the system already knows (MNT_NOWAIT) and a network
// share is dropped by its flag, so no share is ever asked anything.
API int chilli_disks(struct chilli_disk *out, int cap)
{
    int n = getfsstat(NULL, 0, MNT_NOWAIT), k = 0;
    if (n <= 0) return 0;
    struct statfs *all = malloc((size_t)n * sizeof *all);
    if (!all) return 0;
    n = getfsstat(all, n * (int)sizeof *all, MNT_NOWAIT);
    for (int i = 0; i < n && k < cap; i++) {
        struct statfs *f = &all[i];
        int root = strcmp(f->f_mntonname, "/") == 0;
        if (!(f->f_flags & MNT_LOCAL) || strstr(f->f_fstypename, "fuse")) continue;
        // hidden volumes of the system, and disk images that only install something
        if (!root && (f->f_flags & (MNT_DONTBROWSE | MNT_RDONLY))) continue;
        if (!f->f_blocks) continue;
        out[k].total = (int64_t)f->f_blocks * f->f_bsize;
        out[k].free = (int64_t)f->f_bavail * f->f_bsize;
        strlcpy(out[k].mount, f->f_mntonname, sizeof out[k].mount);
        k++;
    }
    free(all);
    return k;
}

// The battery: percent and state (0 on battery, 1 charging, 2 plugged in, not charging). -1 = there is none.
API int chilli_battery(int *percent, int *state)
{
    int found = -1;
    CFTypeRef info = IOPSCopyPowerSourcesInfo();
    if (!info) return -1;
    CFArrayRef list = IOPSCopyPowerSourcesList(info);
    for (CFIndex i = 0; list && i < CFArrayGetCount(list) && found < 0; i++) {
        CFDictionaryRef d = IOPSGetPowerSourceDescription(info, CFArrayGetValueAtIndex(list, i));
        if (!d) continue;
        CFStringRef type = CFDictionaryGetValue(d, CFSTR(kIOPSTypeKey));
        if (!type || CFStringCompare(type, CFSTR(kIOPSInternalBatteryType), 0) != kCFCompareEqualTo) continue;
        int now = 0, max = 0;
        CFNumberRef a = CFDictionaryGetValue(d, CFSTR(kIOPSCurrentCapacityKey));
        CFNumberRef b = CFDictionaryGetValue(d, CFSTR(kIOPSMaxCapacityKey));
        if (!a || !b || !CFNumberGetValue(a, kCFNumberIntType, &now) || !CFNumberGetValue(b, kCFNumberIntType, &max) || max <= 0)
            continue;
        CFStringRef from = CFDictionaryGetValue(d, CFSTR(kIOPSPowerSourceStateKey));
        int plugged = from && CFStringCompare(from, CFSTR(kIOPSACPowerValue), 0) == kCFCompareEqualTo;
        *percent = (now * 100 + max / 2) / max;
        *state = CFDictionaryGetValue(d, CFSTR(kIOPSIsChargingKey)) == kCFBooleanTrue ? 1 : plugged ? 2 : 0;
        found = 0;
    }
    if (list) CFRelease(list);
    CFRelease(info);
    return found;
}

// The product name ("MacBook Pro (14-inch ...)") as the machine states it; returns its length, 0 = not stated.
API int chilli_model(char *out, int cap)
{
    io_registry_entry_t e = IORegistryEntryFromPath(MACH_PORT_NULL, "IODeviceTree:/product");
    if (!e) return 0;
    CFTypeRef v = IORegistryEntryCreateCFProperty(e, CFSTR("product-name"), NULL, 0);
    IOObjectRelease(e);
    int n = 0;
    if (v && CFGetTypeID(v) == CFDataGetTypeID() && cap > 0) {
        CFIndex len = CFDataGetLength(v);
        if (len >= cap) len = cap - 1;
        memcpy(out, CFDataGetBytePtr(v), (size_t)len);
        out[len] = 0;
        n = (int)strlen(out);
    }
    if (v) CFRelease(v);
    return n;
}

// Cores of the graphics processor; 0 = not stated.
API int chilli_gpu_cores(void)
{
    io_service_t s = IOServiceGetMatchingService(MACH_PORT_NULL, IOServiceMatching("IOAccelerator"));
    if (!s) return 0;
    CFTypeRef v = IORegistryEntryCreateCFProperty(s, CFSTR("gpu-core-count"), NULL, 0);
    IOObjectRelease(s);
    int n = 0;
    if (v && CFGetTypeID(v) == CFNumberGetTypeID()) CFNumberGetValue(v, kCFNumberIntType, &n);
    if (v) CFRelease(v);
    return n;
}
