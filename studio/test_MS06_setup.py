"""Offline tests of the installer: a temporary home and simulated systemd only."""
import json
from pathlib import Path
import tempfile
import tarfile
import unittest
from unittest.mock import patch
import subprocess
import MS06_setup as s

ORIGINAL_READ_SERVICE = s.read_service

class FakeSystemd:
    def __init__(self, p):
        self.p = p
        self.active = False
        self.enabled = False
        self.loaded = False
        self.calls = []
        self.fail_start_once = False

    def state(self):
        return s.ServiceState("loaded" if self.loaded else "not-found",
                              "active" if self.active else "inactive",
                              ("enabled" if self.enabled else "disabled") if self.loaded else "",
                              str(self.p.unit) if self.loaded else "", "")

    def call(self, cmd, *args, **kwargs):
        self.calls.append((cmd,*args))
        if cmd == "daemon-reload":
            self.loaded = self.p.unit.is_file()
        elif cmd == "enable":
            assert self.loaded
            self.enabled = True
        elif cmd == "disable":
            self.enabled = False
        elif cmd == "start":
            assert self.loaded
            if self.fail_start_once:
                self.fail_start_once = False
                raise s.SetupError("simulated start failure")
            self.active = True
        elif cmd == "stop":
            self.active = False
        elif cmd == "show-environment":
            return subprocess.CompletedProcess([],0,"WAYLAND_DISPLAY=wayland-7\n","")
        else:
            raise AssertionError((cmd,args))
        return subprocess.CompletedProcess([],0,"","")

class InstallerTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        home = self.root / "home with space"
        home.mkdir()
        self.p = s.Paths(home,home/".config",home/".local/share")
        self.systemd = FakeSystemd(self.p)
        self.daemon = b"#!/bin/bash\n# test daemon\n"
        self.old_daemon = b"#!/bin/bash\n# old\n"
        self.old_unit = b"[Service]\nEnvironment=WAYLAND_DISPLAY=wayland-0\n"
        for name,value in [("NEW_DAEMON",s.content_hash(self.daemon)),("OLD_DAEMON",s.content_hash(self.old_daemon)),
                           ("OLD_UNIT",s.content_hash(self.old_unit)),("read_service",self.systemd.state),
                           ("systemctl",self.systemd.call)]:
            p = patch.object(s,name,value)
            p.start()
            self.addCleanup(p.stop)
        self.payload = self.make_payload("payload")

    def make_payload(self, name):
        payload = self.root/name
        files = {
            "wlmatrix": b'#!/bin/sh\necho "wlmatrix 0.8.0+ms04"\n',
            "MatrixStudio.Desktop": b"#!/bin/sh\nexit 0\n",
            "MatrixStudio.Desktop.dll": name.encode(),
            "credits/LICENSE.wlmatrix": b"MIT",
            "credits/UPSTREAM_NOTICE.md": b"Asaf Saar",
            "matrix-studio.png": b"icon",
            "install-data/wl-screensaver": self.daemon,
            "install-data/config.toml": b'fps = 30\nmonitors = "all"\n',
        }
        for f,data in files.items():
            s.atomic_file(payload/f,data,0o755 if f in {"wlmatrix","MatrixStudio.Desktop"} else 0o644)
        m = {"schema":s.SCHEMA,"rid":s.rid(),"files":s.payload_files(payload)}
        s.atomic_file(payload/"manifest.json",json.dumps(m).encode())
        return payload

    def install(self, payload=None, adopt=False, service="preserve", auto="preserve"):
        s.install(self.p,payload or self.payload,adopt=adopt,service=service,studio_auto=auto)

    def legacy(self, active=True, enabled=False, autostart=True):
        p = self.p
        menu,auto,_ = s.desktop_files(p)
        old = p.releases/"ms053-legacy"
        s.atomic_file(old/"MatrixStudio.Desktop.dll",b"old")
        s.atomic_file(old/"credits/LICENSE.wlmatrix",b"MIT")
        s.atomic_link(p.current,str(old))
        s.atomic_file(p.renderer,(self.payload/"wlmatrix").read_bytes(),0o755)
        s.atomic_file(p.daemon,self.old_daemon,0o755)
        s.atomic_file(p.unit,self.old_unit)
        launcher = "#!/bin/bash\n" + s.LAUNCHER + "\nexec /usr/bin/dotnet " + s.shlex.quote(str(p.current/"MatrixStudio.Desktop.dll")) + ' "$@"\n'
        s.atomic_file(p.launcher,launcher.encode(),0o755)
        s.atomic_file(p.menu,menu)
        if autostart: s.atomic_file(p.auto,auto)
        self.systemd.loaded = True
        self.systemd.active = active
        self.systemd.enabled = enabled
        return old

    def private_data(self):
        p = self.p
        values = {p.config_file:b"# custom\nfps = 60\n",
                  p.config_file.parent/"profiles.json":b'{"my":"profiles"}',
                  p.config_file.parent/"studio-settings.json":b'{"TrayEnabled":false,"Language":"es"}'}
        for path,data in values.items(): s.atomic_file(path,data)
        return values

    def assert_private(self, values):
        for path,value in values.items(): self.assertEqual(value,path.read_bytes())

    def test_fresh_install_and_uninstall(self):
        p = self.p
        self.install()
        self.assertTrue(self.systemd.active)
        self.assertTrue(self.systemd.enabled)
        self.assertFalse(p.auto.exists())
        self.assertTrue(p.renderer.is_file())
        self.assertTrue(s.validate_receipt(p))
        self.assertEqual(s.UNIT_BYTES,p.unit.read_bytes())
        self.assertEqual(b'fps = 30\nmonitors = "all"\n',p.config_file.read_bytes())
        private = self.private_data()
        s.uninstall(p)
        self.assertFalse(self.systemd.active)
        self.assertFalse(self.systemd.enabled)
        for f in (p.renderer,p.daemon,p.unit,p.menu,p.auto,p.launcher,p.current,p.receipt):
            self.assertFalse(s.present(f),str(f))
        self.assertEqual([],list(p.releases.iterdir()))
        self.assert_private(private)

    def test_explicit_legacy_migration_preserves_autostart_service_and_data(self):
        p = self.p
        old = self.legacy()
        private = self.private_data()
        with self.assertRaisesRegex(s.SetupError,"adopt-legacy"): self.install()
        self.assertEqual(old,p.current.resolve())
        self.install(adopt=True)
        self.assertTrue(self.systemd.active)
        self.assertFalse(self.systemd.enabled)
        self.assertEqual(self.old_unit,p.unit.read_bytes())
        self.assertEqual(s.desktop_files(p)[1],p.auto.read_bytes())
        self.assertTrue(old.exists())
        backups = list((p.data/"backups").glob("legacy-*/index.json"))
        self.assertEqual(1,len(backups))
        self.assert_private(private)
        s.uninstall(p)
        self.assertTrue(old.exists())
        self.assertTrue(backups[0].exists())
        self.assert_private(private)

    def test_update_preserves_disabled_service_and_studio_login(self):
        p = self.p
        self.install(service="off",auto="on")
        first = p.current.resolve()
        self.systemd.enabled = True   # user enabled at login, but stopped now
        self.install(self.make_payload("new"))
        self.assertTrue(self.systemd.enabled)
        self.assertFalse(self.systemd.active)
        self.assertTrue(p.auto.exists())
        self.assertTrue(first.exists())
        self.assertNotEqual(first,p.current.resolve())
        self.assertEqual(b"new",(p.current/"MatrixStudio.Desktop.dll").read_bytes())

    def test_fresh_start_failure_rolls_back(self):
        p = self.p
        self.systemd.fail_start_once = True
        with self.assertRaisesRegex(s.SetupError,"simulated start failure"): self.install()
        self.assertFalse(self.systemd.loaded)
        self.assertFalse(self.systemd.active)
        self.assertFalse(self.systemd.enabled)
        for f in (p.renderer,p.daemon,p.unit,p.menu,p.auto,p.launcher,p.current,p.receipt,p.config_file):
            self.assertFalse(s.present(f),str(f))
        self.assertEqual([],list(p.releases.iterdir()))

    def test_update_failure_restores_old_release_and_running_service(self):
        p = self.p
        self.install(auto="on")
        first = p.current.resolve()
        receipt = p.receipt.read_bytes()
        autostart = p.auto.read_bytes()
        private = self.private_data()
        self.systemd.fail_start_once = True
        with self.assertRaisesRegex(s.SetupError,"simulated start failure"):
            self.install(self.make_payload("bad"),auto="off")
        self.assertEqual(first,p.current.resolve())
        self.assertEqual(receipt,p.receipt.read_bytes())
        self.assertEqual(autostart,p.auto.read_bytes())
        self.assertTrue(self.systemd.active)
        self.assertTrue(self.systemd.enabled)
        self.assert_private(private)

    def test_foreign_file_is_not_overwritten(self):
        p = self.p
        s.atomic_file(p.menu,b"unrelated desktop entry")
        with self.assertRaisesRegex(s.SetupError,"Unknown or modified"):
            self.install(adopt=True)
        self.assertEqual(b"unrelated desktop entry",p.menu.read_bytes())
        self.assertFalse(p.renderer.exists())
        self.assertEqual([],self.systemd.calls)

    def test_modified_managed_file_refuses_uninstall(self):
        p = self.p
        self.install()
        s.atomic_file(p.launcher,b"external modification")
        with self.assertRaisesRegex(s.SetupError,"Studio launcher changed"):
            s.uninstall(p)
        self.assertTrue(self.systemd.active)
        self.assertEqual(b"external modification",p.launcher.read_bytes())
        self.assertTrue(p.receipt.exists())

    def test_corrupt_release_refused_before_any_systemd_calls(self):
        s.atomic_file(self.payload/"MatrixStudio.Desktop.dll",b"tampered")
        with self.assertRaisesRegex(s.SetupError,"differs from"):
            self.install()
        self.assertEqual([],self.systemd.calls)

    def test_running_studio_prevents_mutation(self):
        p = self.p
        with s.lock(p.studio_lock,"busy"):
            with self.assertRaisesRegex(s.SetupError,"Quit Studio"):
                self.install()
        self.assertFalse(p.renderer.exists())

    def test_busy_renderer_restores_previously_running_service(self):
        p = self.p
        old = self.legacy()
        with s.lock(p.renderer_lock,"busy"):
            with self.assertRaisesRegex(s.SetupError,"Close the screensaver"):
                self.install(adopt=True)
        self.assertTrue(self.systemd.active)
        self.assertEqual(old,p.current.resolve())
        self.assertFalse(p.receipt.exists())

    def test_fresh_install_does_not_replace_existing_config(self):
        private = self.private_data()
        self.install(service="off")
        self.assert_private(private)

    def test_release_builder_uses_isolated_rust_target_and_self_contained_studio(self):
        root = self.root / "source"
        renderer = root / "wlmatrix-ms01"
        s.atomic_file(root/"src/MatrixStudio.Desktop/MatrixStudio.Desktop.csproj",b"<Project/>")
        s.atomic_file(root/"src/MatrixStudio.Core/StudioText.cs",b"// fixture")
        s.atomic_file(root/"daemon/wl-screensaver",self.daemon)
        s.atomic_file(root/"credits/LICENSE.wlmatrix",b"MIT")
        s.atomic_file(root/"credits/UPSTREAM_NOTICE.md",b"Asaf Saar")
        s.atomic_file(root/"credits/matrix-studio.png",b"icon")
        s.atomic_file(renderer/"Cargo.toml",b"[package]")
        s.atomic_file(renderer/"dist/config.toml",b"fps = 30")
        # A legacy symlink may still resolve to this executable: build must not modify it.
        old = renderer/"target/release/wlmatrix"
        s.atomic_file(old,b"untouched",0o755)
        real_run = s.run
        calls = []
        def build(args, **kw):
            calls.append([str(x) for x in args])
            if args[0] == "cargo":
                target = Path(args[args.index("--target-dir")+1])
                self.assertEqual(renderer/"target/ms06",target)
                self.assertIn("--locked",args)
                s.atomic_file(target/"release/wlmatrix",(self.payload/"wlmatrix").read_bytes(),0o755)
            elif args[0] == "dotnet":
                self.assertEqual("true",args[args.index("--self-contained")+1])
                self.assertEqual(s.rid(),args[args.index("-r")+1])
                out = Path(args[args.index("-o")+1])
                s.atomic_file(out/"MatrixStudio.Desktop",b"#!/bin/sh\nexit 0\n",0o755)
                s.atomic_file(out/"MatrixStudio.Desktop.dll",b"published")
            else:
                return real_run(args,**kw)
            return subprocess.CompletedProcess(args,0,"","")
        out = self.root/"release.tar.gz"
        with patch.object(s.shutil,"which",return_value="/fake"), patch.object(s,"run",side_effect=build), patch("collect_licenses.collect") as audit:
            s.bundle(root,renderer,out)
            audit.assert_called_once()
        self.assertEqual(b"untouched",old.read_bytes())
        extract = self.root/"extracted"
        with tarfile.open(out,"r:gz") as archive:
            names = archive.getnames()
            self.assertIn("MS06_setup.py",names)
            self.assertIn("payload/manifest.json",names)
            archive.extractall(extract,filter="data")
        s.verify_payload(extract/"payload")
        self.install(extract/"payload",service="off")
        self.assertEqual(b"published",(self.p.current/"MatrixStudio.Desktop.dll").read_bytes())
        self.assertTrue(any(x[0]=="cargo" for x in calls))
        self.assertTrue(any(x[0]=="dotnet" for x in calls))

    def test_real_state_parser_rejects_foreign_or_masked_states(self):
        # Exercise the real parser separately from the lifecycle fake.
        with patch("MS06_setup.read_service", ORIGINAL_READ_SERVICE):
            stdout = "LoadState=not-found\nActiveState=inactive\nUnitFileState=\nFragmentPath=\nDropInPaths=\n"
            with patch.object(s,"systemctl",return_value=subprocess.CompletedProcess([],1,stdout,"")):
                self.assertTrue(s.read_service().missing)
            masked = stdout.replace("not-found","masked")
            with patch.object(s,"systemctl",return_value=subprocess.CompletedProcess([],0,masked,"")):
                with self.assertRaises(s.SetupError): s.read_service()

    def test_explicit_service_change_and_auto_change(self):
        self.install(service="off",auto="on")
        self.install(service="on",auto="off")
        self.assertTrue(self.systemd.active)
        self.assertTrue(self.systemd.enabled)
        self.assertFalse(self.p.auto.exists())

if __name__ == "__main__":
    unittest.main()
