// Tests of the pseudo terminal helper (chillipty.c). Prints one line per check; the exit code is the number of failures.
#include <poll.h>
#include <signal.h>
#include <stdio.h>
#include <string.h>
#include <time.h>
#include <unistd.h>

int chilli_pty_spawn(const char *, char *const[], char *const[], const char *, int, int, int, int *);
int chilli_pty_resize(int, int, int);
int chilli_wait(int);

// Runs one shell command to its end and collects what it wrote.
static int run(const char *sh, char *out, int cap, int *code)
{
    char *a[] = {"zsh", "-fc", (char *)sh, 0};
    char *e[] = {"PATH=/usr/bin:/bin", "TERM=xterm-256color", 0};
    int m;
    int p = chilli_pty_spawn("/bin/zsh", a, e, "/tmp", 93, 31, -1, &m);
    if (p < 0) return p;
    int n = 0, r;
    while (n < cap - 1 && (r = read(m, out + n, cap - 1 - n)) > 0) n += r;
    out[n] = 0;
    *code = chilli_wait(p);
    close(m);
    return p;
}

// Reads all the time, like the app: a shell waits for its output to be taken. Stops at "want" (after "from") or after ms.
static int upto(int m, char *o, int *n, int cap, int from, const char *want, int ms)
{
    struct timespec a, b;
    clock_gettime(CLOCK_MONOTONIC, &a);
    for (;;) {
        o[*n] = 0;
        if (want && strstr(o + from, want)) return 1;
        clock_gettime(CLOCK_MONOTONIC, &b);
        int left = ms - (int)((b.tv_sec - a.tv_sec) * 1000 + (b.tv_nsec - a.tv_nsec) / 1000000);
        if (left <= 0) return 0;
        struct pollfd p = {m, POLLIN, 0};
        if (poll(&p, 1, left) <= 0) continue;
        int r = read(m, o + *n, cap - 1 - *n);
        if (r <= 0) {
            o[*n] = 0;
            return want && strstr(o + from, want) != 0;
        }
        *n += r;
    }
}

static int bad;

static void T(const char *n, int ok)
{
    printf("%s %s\n", ok ? "ok  " : "FAIL", n);
    if (!ok) bad++;
}

int main()
{
    char o[8192];
    int c;
    signal(SIGPIPE, SIG_IGN);

    run("stty size; tty; pwd; exit 7", o, sizeof o, &c);
    T("size 31 93", !!strstr(o, "31 93"));
    T("has a tty", !!strstr(o, "/dev/ttys"));
    T("cwd", !!strstr(o, "/tmp"));
    T("exit code", c == 7);
    run("ps -o tpgid=,pgid= -p $$ ; ls /dev/fd | tr '\\n' ' '", o, sizeof o, &c);
    printf("     fds/pgid: %s\n", o);
    run("kill -PIPE $$; echo alive", o, sizeof o, &c);
    T("SIGPIPE is default again", c == 128 + 13 && !strstr(o, "alive"));

    char *a[] = {"nope", 0};
    char *e[] = {0};
    int m;
    T("missing program = -ENOENT", chilli_pty_spawn("/no/such", a, e, "/tmp", 80, 24, -1, &m) == -2);
    T("missing folder = -ENOENT", chilli_pty_spawn("/bin/zsh", a, e, "/no/such", 80, 24, -1, &m) == -2);

    char *z[] = {"zsh", "-f", "-i", 0};
    char *ze[] = {"PATH=/usr/bin:/bin", "TERM=dumb", 0};
    int p = chilli_pty_spawn("/bin/zsh", z, ze, "/tmp", 80, 24, -1, &m);
    int n = 0, k;
    T("prompt appears", upto(m, o, &n, sizeof o, 0, "% ", 5000));
    k = n;
    write(m, "echo go; sleep 30\n", 18);
    T("program runs", upto(m, o, &n, sizeof o, k, "\ngo", 5000));
    usleep(200000);
    k = n;
    write(m, "\003", 1);
    T("Ctrl+C gives the prompt back", upto(m, o, &n, sizeof o, k, "% ", 5000));
    k = n;
    write(m, "echo rc=$?\n", 11);
    T("Ctrl+C reaches the program", upto(m, o, &n, sizeof o, k, "rc=130", 5000));
    chilli_pty_resize(m, 120, 40);
    k = n;
    write(m, "stty size; exit\n", 16);
    T("resize", upto(m, o, &n, sizeof o, k, "40 120", 5000));
    upto(m, o, &n, sizeof o, n, 0, 300);
    close(m);
    chilli_wait(p);
    return bad;
}
