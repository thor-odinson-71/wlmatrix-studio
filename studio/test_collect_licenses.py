from pathlib import Path
import tempfile
import unittest
import json
import hashlib
import collect_licenses as c

class LicenseInventoryTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.base=Path(self.temp.name)
        self.credits=self.base/"credits"
        self.out=self.credits/"third-party-licenses"
        self.out.mkdir(parents=True)
    def put(self,path,data):
        path.parent.mkdir(parents=True,exist_ok=True)
        path.write_text(data,encoding="utf-8")
        return path
    def test_exact_license_and_notice_bytes_preserved(self):
        pkg=self.base/"pkg"
        self.put(pkg/"LICENSE-MIT","Copyright fixture\nPermission…")
        self.put(pkg/"nested"/"THIRD-PARTY-NOTICES.txt","Notices")
        self.put(pkg/"README.md","not a license")
        item=c.entry(self.out,"cargo","abc","1.0",pkg,"MIT",None)
        self.assertEqual([],item["review"])
        self.assertEqual(2,len(item["documents"]))
        self.assertEqual("Copyright fixture\nPermission…",(self.out/item["documents"][0]).read_text())
    def test_missing_evidence_is_explicit(self):
        item=c.entry(self.out,"nuget","NoLicense","2",None,None,None)
        self.assertEqual(3,len(item["review"]))
        self.assertFalse(item["documents"])
    def test_target_graph_excludes_unreachable_packages(self):
        dep=self.base/"dep"
        self.put(dep/"LICENSE","MIT text")
        meta={"workspace_members":["root"],"resolve":{"root":"root","nodes":[
            {"id":"root","dependencies":["dep"]},{"id":"dep","dependencies":[]}]},
            "packages":[{"id":"root"},{"id":"dep","name":"dep","version":"0.1",
            "manifest_path":str(dep/"Cargo.toml"),"license":"MIT"},{"id":"other"}]}
        items=c.cargo_entries(meta,self.out)
        self.assertEqual(["dep"],[p["name"] for p in items])
    def test_nuget_runtime_and_native_host_evidence(self):
        folder=self.base/"packages"
        dep=folder/"sample"/"1.0"
        self.put(dep/"sample.nuspec",'<package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata><license type="file">COPYING.md</license><repository url="https://example.invalid/repo"/></metadata></package>')
        self.put(dep/"COPYING.md","license evidence")
        runtime=folder/"microsoft.netcore.app.runtime.linux-x64"/"10.0.1"
        self.put(runtime/"runtime.nuspec",'<package><metadata><license type="expression">MIT</license></metadata></package>')
        self.put(runtime/"LICENSE.txt","runtime license")
        host=self.base/"packs"/"Microsoft.NETCore.App.Host.linux-x64"/"10.0.1"
        self.put(host/"LICENSE.TXT","host license")
        deps={"runtimeTarget":{"name":".NETCoreApp,Version=v10.0/linux-x64"},"libraries":{
            "Sample/1.0":{"type":"package"},"runtimepack.Microsoft.NETCore.App.Runtime.linux-x64/10.0.1":{"type":"runtimepack"},"Studio/1.2":{"type":"project"}}}
        a={"packageFolders":{str(folder):{}},"libraries":{}}
        items=c.nuget_entries(deps,a,self.out,"linux-x64",[self.base/"packs"])
        self.assertEqual(3,len(items))
        by_name={p["name"]:p for p in items}
        self.assertEqual([],by_name["Sample"]["review"])
        self.assertTrue(by_name["Microsoft.NETCore.App.Host.linux-x64"]["documents"])
        self.assertIn("license declaration not found",by_name["Microsoft.NETCore.App.Host.linux-x64"]["review"])
        report=c.write_inventory(self.credits,items,"linux-x64")
        self.assertEqual(3,len(report["packages"]))
        self.assertNotIn(str(self.base),(self.out/"inventory.json").read_text())
    def test_external_license_symlink_not_copied(self):
        pkg=self.base/"package"
        pkg.mkdir()
        secret=self.put(self.base/"secret","secret")
        (pkg/"LICENSE").symlink_to(secret)
        item=c.entry(self.out,"cargo","unsafe","1",pkg,"MIT",None,["LICENSE"])
        self.assertFalse(item["documents"])
        self.assertTrue(item["review"])

    def test_versioned_supplement_verifies_bytes_and_preserves_other_flags(self):
        path=self.put(self.base/"license-evidence"/"sample"/"LICENSE","Original MIT")
        b=path.read_bytes()
        blob=hashlib.sha1(b"blob "+str(len(b)).encode()+b"\x00"+b).hexdigest()
        s={"ecosystem":"nuget","name":"Sample","version":"1.0","license":"MIT",
           "documents":[{"file":"sample/LICENSE","source":"https://example.invalid/LICENSE","blob":blob}],"note":"original"}
        self.put(self.base/"license-evidence"/"supplements.json",json.dumps([s]))
        item=c.entry(self.out,"nuget","Sample","1.0",None,"MIT",None)
        other=c.entry(self.out,"nuget","Sample","2.0",None,"MIT",None)
        c.apply_supplements(self.base,self.out,[item,other])
        self.assertEqual(["package source or pack not located"],item["review"])
        self.assertIn("license text not located in package",other["review"])
        self.assertEqual(b,(self.out/item["documents"][0]).read_bytes())
        path.write_text("changed")
        with self.assertRaises(ValueError):
            c.apply_supplements(self.base,self.out,[item])

    def test_mpl_source_archive_is_distributed(self):
        pkg=self.base/"registry"/"src"/"index"/"option-ext-0.2.0"
        self.put(pkg/"LICENSE","MPL text")
        archive=self.put(self.base/"registry"/"cache"/"index"/"option-ext-0.2.0.crate","original package archive")
        meta={"workspace_members":["root"],"resolve":{"root":"root","nodes":[
            {"id":"root","dependencies":["dep"]},{"id":"dep","dependencies":[]}]},
            "packages":[{"id":"root"},{"id":"dep","name":"option-ext","version":"0.2.0",
            "manifest_path":str(pkg/"Cargo.toml"),"license":"MPL-2.0"}]}
        item=c.cargo_entries(meta,self.out)[0]
        self.assertEqual([],item["review"])
        self.assertEqual(archive.read_bytes(),(self.out/item["source_archive"]).read_bytes())
        archive.unlink()
        self.assertIn("MPL-covered original source archive unavailable",c.cargo_entries(meta,self.out)[0]["review"])

if __name__=="__main__":unittest.main()
