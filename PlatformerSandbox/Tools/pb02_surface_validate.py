"""Run authored-content preflight, all C# regressions and the DesktopGL build.
Use --preflight-only on a machine without the .NET SDK (not a runtime pass).
"""
import argparse, datetime, os, pathlib, shutil, subprocess, sys
ROOT=pathlib.Path(__file__).resolve().parents[1]
def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--preflight-only',action='store_true')
    parser.add_argument('--quick',action='store_true',help='PB01/PB02/CM02 and level-menu tests only, instead of the full C# suite')
    args=parser.parse_args()
    for pattern in ('test_pb01.py','test_pb02_surface.py','test_cm02.py'):
        result=subprocess.run([sys.executable,'-m','unittest','discover','-s','Tools','-p',pattern,'-v'],cwd=ROOT)
        if result.returncode:return result.returncode
    if args.preflight_only:
        print('Content preflight passed. C# tests and build NOT RUN.');return 0
    if not shutil.which('dotnet'):
        print('.NET SDK missing; C# tests/build NOT RUN.',file=sys.stderr);return 2
    output=ROOT/'Benchmarks'/'PB02Surface'/datetime.datetime.now().strftime('%Y%m%d-%H%M%S')
    output.mkdir(parents=True,exist_ok=False)
    env=dict(os.environ,PS_PB02_REPORT_DIR=str(output))
    cmd=['dotnet','test','PlatformerSandbox.Tests/PlatformerSandbox.Tests.csproj','-c','Release','--results-directory',str(output),'--logger','trx;LogFileName=regressions.trx']
    if args.quick:cmd+=['--filter','FullyQualifiedName~PB01|FullyQualifiedName~PB02|FullyQualifiedName~CM02|FullyQualifiedName~GameLevelSelectionTests']
    with (output/'validation.log').open('w',encoding='utf-8') as log:
        for command in (cmd,['dotnet','build','Platforms/DesktopGL/PlatformerSandbox.DesktopGL.csproj','-c','Release']):
            print(' '.join(command),flush=True)
            with subprocess.Popen(command,cwd=ROOT,env=env,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8',errors='replace') as proc:
                for line in proc.stdout:print(line,end='');log.write(line)
                if proc.wait():return proc.returncode
    print('Validation reports:',output);return 0
if __name__=='__main__':sys.exit(main())
