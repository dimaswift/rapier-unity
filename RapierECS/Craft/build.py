"""Rebuild single-solid props with SolidCraft CLI. Local XY is the stage plane.
Checks before export          expected bbox mm   holes (through)                 tolerance
Button                         40 x 40 x 8         4 x D4 @ (+/-5,+/-5)            .01 mm
Wheel                          60 x 60 x 10        D8 at centre, 6 x D10 r=19       .01 mm
Cushion                        42 x 38 x 22        0                                 .01 mm
Rail                           96 x 18 x 14        0                                 .01 mm
Bobbin                         32 x 32 x 34        D7 at centre                      .01 mm
All one closed body, no assembly fits. Change thickness by 1 mm and check rebuild.
"""
from pathlib import Path
import os,json,subprocess,math
base = Path(__file__).resolve().parent
cli=os.getenv('SOLIDCRAFT_CLI','/Applications/SolidCraft.app/Contents/MacOS/solidcraft-cli')
out=base.parent/'Assets/Threadmill/Resources/Craft'
out.mkdir(parents=True,exist_ok=True)
def cmd(id,**p): steps.append(dict(command=id,params=p))
def cyl(name,r,h,z=0,op='new'):
    cmd('solid.cylinder',name=name,operation=op,radius=r,height=h,base=[0,0,z])
def fillet(name,r,*edges): cmd('solid.fillet',name=name,radius=r,edges=edges)
def hole(x,y,d):
    holes.append((x,y,d))
    cmd('solid.hole',name='Eyelet'+str(len(holes)),diameter=d,position=[x,y,'T'])
def run(*args):
    return json.loads(subprocess.check_output([cli,*map(str,args)]))
for name,w,h,t in [('Button',40,40,8),('Wheel',60,60,10),('Cushion',42,38,22),('Rail',96,18,14),('Bobbin',32,32,34)]:
    steps=[]; holes=[]
    cmd('parameters.add',name='T',expression=f'{t} mm')
    x=w/2; y=h/2
    if name in ('Rail','Cushion'):
        cmd('solid.box',name='Blank',length=w,width=h,height='T',corner=[-x,-y,0],operation='new')
        fillet('RoundCorners',4 if name=='Rail' else 12,*[[a,b,t/2] for a in (x,-x) for b in (y,-y)])
        fillet('SoftEdges',2 if name=='Rail' else 8,[0,y,0],[0,y,t])
    elif name=='Bobbin':
        cyl('Base',16,5)
        cyl('Drum',10,'T-10',5,'join')
        cyl('Crown',16,5,'T-5','join')
        fillet('Rims',1.4,[16,0,0],[16,0,5],[16,0,29],[16,0,34])
        hole(0,0,7)
    else:
        cyl('Blank',x,'T')
        fillet('Rim',2,[0,y,0],[0,y,t])
        if name=='Button':
            cyl('Inset',16,3,'T-1.6','cut')
            for i in (-5,5):
                for j in (-5,5):
                    hole(i,j,4)
        else:
            hole(0,0,8)
            for i in range(6):
                a=i*math.pi/3
                hole(19*math.cos(a),19*math.sin(a),10)
    path=base/(name+'.json')
    path.write_text(json.dumps({'commands':steps},indent=2)+'\n')
    for delta in [1,0]:
        report=run('eval',path,'--param',f'T={t+delta} mm')
        assert report['body_count']==1
        b=report['bodies'][0]
        size=[a-z for a,z in zip(b['bbox']['max'],b['bbox']['min'])]
        assert b['closed'] and all(abs(a-e)<.01 for a,e in zip(size,[w,h,t+delta])),(name,size)
        assert not any(step['error'] for step in report['timeline'])
    if holes:
        cmd('inspect.holes',body=b['name'])
        res=json.loads(subprocess.check_output([cli,'run','-','--results'],input=json.dumps({'commands':steps}).encode()))[-1]
        assert not res['unchecked']
        drilled=[item for item in res['holes'] if item['through']]
        assert len(drilled)==len(holes),drilled
        for a,b,d in holes:
            assert any(math.dist([a,b,d],v['center'][:2]+[v['diameter']])<.01 for v in drilled)
    print(name,size,len(holes),'holes, PASS',flush=True)
    subprocess.run([cli,'run',str(path),'--quiet','--chord','0.06','--save',str(base/(name+'.sc')),'--out',str(out/(name+'.obj'))],check=True)
