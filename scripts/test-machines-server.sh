# Tests only: sets up a throwaway Alpine WSL distro (never a real server) with sshd on 127.0.0.1:22922.
#   wsl --import chilli-ssh-test <empty folder> alpine-minirootfs-x86_64.tar.gz --version 2
#   wsl -d chilli-ssh-test -u root -- sh -c "$(cat scripts/test-machines-server.sh)" ; wsl --terminate chilli-ssh-test
#   wsl -d chilli-ssh-test -u root -- /usr/sbin/sshd -D -e      (keep running), then: SafeTests.exe machines chilli-ssh-test
#   remove:  wsl --terminate chilli-ssh-test ; wsl --unregister chilli-ssh-test
set -e
printf '[automount]\nenabled=false\n[interop]\nenabled=false\nappendWindowsPath=false\n' > /etc/wsl.conf
apk add --no-cache openssh tmux shadow bash >/dev/null
ssh-keygen -A >/dev/null 2>&1
useradd -m -s /bin/bash dev; echo 'dev:*' | chpasswd -e
useradd -M -s /sbin/nologin -d / filesonly; echo 'filesonly:*' | chpasswd -e
useradd -m -s /bin/bash notmux; echo 'notmux:*' | chpasswd -e
mkdir -p /etc/ssh/chilli_keys /home/dev/.ssh /home/notmux/.ssh; chown -R dev:dev /home/dev/.ssh; chown -R notmux:notmux /home/notmux/.ssh; chmod 700 /home/dev/.ssh /home/notmux/.ssh; chmod 755 /etc/ssh/chilli_keys
cat > /etc/ssh/sshd_config <<'C'
Port 22922
ListenAddress 127.0.0.1
PasswordAuthentication no
KbdInteractiveAuthentication no
PermitRootLogin no
Subsystem sftp internal-sftp
PidFile /run/sshd-test.pid
Include /etc/ssh/sshd_config.d/*.conf
C
sed -i '/^Include/d' /etc/ssh/sshd_config; mkdir -p /etc/ssh/sshd_config.d
sed -i '1i Include /etc/ssh/sshd_config.d/*.conf' /etc/ssh/sshd_config
/usr/sbin/sshd -t && echo config-ok; /usr/sbin/sshd -V 2>&1 | head -1; tmux -V
