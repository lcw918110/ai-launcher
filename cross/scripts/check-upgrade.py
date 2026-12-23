"""macOS: run only against a disposable layout, never the active app or user profile."""
from pathlib import Path
import os, shutil, subprocess as sp, sys, tempfile

root = Path(__file__).resolve().parents[1]
name = 'AI启动器-cross.app'
exe = Path('Contents/MacOS/AiLauncher.App')
source = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else root/'artifacts'/name

def require(value, message):
    if not value:
        raise RuntimeError(message)
    print('PASS', message, flush=True)

with tempfile.TemporaryDirectory(prefix='upgrade test ', dir=root/'artifacts') as directory:
    lab = Path(directory)
    home = lab/'home'
    apps = home/'Applications'
    apps.mkdir(parents=True)
    (apps/'.installer-test').touch()
    dest = apps/name
    (lab/'scripts').mkdir()
    (lab/'artifacts').mkdir()
    (lab/'tmp').mkdir()
    script = lab/'scripts/install-mac.sh'
    shutil.copy2(root/'scripts/install-mac.sh', script)
    package = lab/'artifacts'/name
    sp.run(['ditto',source,package],check=True)
    env = dict(os.environ, HOME=str(home), TMPDIR=str(lab/'tmp'))
    data = ['.config/ai-launcher/config.json','.config/ai-launcher/last-copy.json','.ssh/config','Library/Logs/ai-launcher/test.log','Library/Caches/ai-launcher/relay/partial']
    for i, key in enumerate(data):
        path = home/key
        path.parent.mkdir(parents=True,exist_ok=True)
        path.write_text('{"dirs":["/sample"],"custom":true}' if i==0 else 'fixture '+str(i))
    def snapshot():
        return [(p.read_bytes(),p.stat().st_mtime_ns) for p in (home/x for x in data)]
    before = snapshot()
    def install(extra=None):
        return sp.run(['zsh',script,'--test-root',apps],env={**env,**(extra or {})},capture_output=True,text=True,timeout=90)
    def success():
        r = install()
        if r.returncode: raise RuntimeError(r.stdout+r.stderr)
        sp.run(['diff','-qr',dest,package],check=True)
        require(not (apps/'.ai-launcher-install.lock').exists(), 'no lock after successful install')
        require(snapshot()==before,'bundle identical; five data files unchanged')
    success()
    # Use a valid, distinct old signed package, not just another identical copy.
    plist = dest/'Contents/Info.plist'
    sp.run(['/usr/libexec/PlistBuddy','-c','Set :CFBundleShortVersionString 0.1.0',plist],check=True)
    (dest/'Contents/Resources/obsolete').touch()
    sp.run(['codesign','--force','--sign','-',dest],check=True)
    old = plist.read_bytes()
    def intact():
        return plist.read_bytes()==old and (dest/'Contents/Resources/obsolete').exists() and snapshot()==before
    lock = apps/'.ai-launcher-install.lock'
    lock.mkdir()
    try:
        require(install().returncode != 0 and intact(),'concurrent installer refused before replacing old app')
    finally:
        lock.rename(lab/'released-test-lock')
    result = install({'AI_LAUNCHER_TEST_FAIL_AFTER_SWAP':'1'})
    require(result.returncode!=0 and '已回退' in result.stderr and intact(),'rollback after replacement restores signed old app')
    sp.run(['codesign','--verify','--deep','--strict',dest],check=True)
    success()
    require(not (dest/'Contents/Resources/obsolete').exists(),'obsolete files removed')
    require(not lock.exists(),'installer lock released')
    require(len(list(apps.glob('*.app')))==1,'one fixed installation')
    require(not (lab/'tmp/ai-launcher-debug.log').exists(),'selftest does not write normal debug log')
    require(not list((lab/'tmp').glob('fake-*.command.started')),'no orphan test markers')
    probe = sp.run([dest/exe,'--selftest','--instance-probe'],env=env,capture_output=True,text=True,timeout=30)
    require(probe.returncode==0 and 'INSTANCE PASS' in probe.stdout,'two processes excluded, lock reusable on exit')
