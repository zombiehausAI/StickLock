# Binary RPM of the self-contained StickLock Linux build.
# Invoked by scripts/build-rpm.sh, which supplies: pkg_version, stage_dir, desktop_file

%global debug_package %{nil}
%global _build_id_links none
# Do not strip or rewrite the bundled .NET runtime binaries.
%global __strip /bin/true
%define __os_install_post %{nil}
# Everything is bundled; do not let rpm scan the .NET files for bogus library dependencies.
AutoReqProv: no

Name:           sticklock
Version:        %{pkg_version}
Release:        1
Summary:        Flight controller slot synchronizer for Star Citizen, Elite Dangerous and other sims
License:        MIT
URL:            https://github.com/zombiehausAI/StickLock
BuildArch:      x86_64
Recommends:     zenity
Recommends:     libnotify
Suggests:       chromium

%description
StickLock keeps flight sticks, throttles and pedals locked to fixed slots so
Star Citizen, Elite Dangerous and other simulators (native or under Wine/Proton)
keep their bindings aligned after USB hubs power-cycle or controllers
re-enumerate. It watches for hardware changes from the system tray, edits the
game's binding files with backups, and includes a graphical button mapper.

This is a self-contained build; no separate .NET runtime is required.

%prep
%build

%install
rm -rf %{buildroot}
install -d %{buildroot}/usr/lib/sticklock
cp -a %{stage_dir}/. %{buildroot}/usr/lib/sticklock/
# install.sh and the template desktop file are only for the tarball.
rm -f %{buildroot}/usr/lib/sticklock/install.sh %{buildroot}/usr/lib/sticklock/sticklock.desktop

install -d %{buildroot}/usr/bin
ln -s /usr/lib/sticklock/StickLock %{buildroot}/usr/bin/sticklock

install -d %{buildroot}/usr/share/applications
sed -e 's|@INSTALL_DIR@/StickLock|sticklock|' -e 's|@INSTALL_DIR@/wwwroot/icon.png|sticklock|' \
    %{desktop_file} > %{buildroot}/usr/share/applications/sticklock.desktop

install -d %{buildroot}/usr/share/icons/hicolor/512x512/apps
install -m 0644 %{stage_dir}/wwwroot/icon.png %{buildroot}/usr/share/icons/hicolor/512x512/apps/sticklock.png

%post
update-desktop-database /usr/share/applications >/dev/null 2>&1 || :
gtk-update-icon-cache -q /usr/share/icons/hicolor >/dev/null 2>&1 || :

%postun
update-desktop-database /usr/share/applications >/dev/null 2>&1 || :
gtk-update-icon-cache -q /usr/share/icons/hicolor >/dev/null 2>&1 || :

%files
%defattr(-,root,root,-)
/usr/lib/sticklock
/usr/bin/sticklock
/usr/share/applications/sticklock.desktop
/usr/share/icons/hicolor/512x512/apps/sticklock.png
