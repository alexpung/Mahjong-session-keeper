# Draws the Chinese dragon used on the win screen (wwwroot/img/dragon.svg) and its head alone for the
# guest win alert (dragon-head.svg): python3 gen.py dragon.svg dragon-head.svg
import math, sys
def cr(pts, n=24):
    # Catmull-Rom spline through pts
    out=[]
    P=[pts[0]]+pts+[pts[-1]]
    for i in range(1,len(P)-2):
        p0,p1,p2,p3=P[i-1],P[i],P[i+1],P[i+2]
        for k in range(n):
            t=k/n; t2=t*t; t3=t2*t
            out.append(tuple(0.5*((2*p1[j])+(-p0[j]+p2[j])*t+(2*p0[j]-5*p1[j]+4*p2[j]-p3[j])*t2+(-p0[j]+3*p1[j]-3*p2[j]+p3[j])*t3) for j in (0,1)))
    out.append(pts[-1]); return out
def resample(pl, step):
    d=[0]
    for a,b in zip(pl,pl[1:]): d.append(d[-1]+math.dist(a,b))
    L=d[-1]; out=[]; s=0; i=0
    while s<=L:
        while d[i+1]<s: i+=1
        f=(s-d[i])/max(d[i+1]-d[i],1e-9); a,b=pl[i],pl[i+1]
        out.append((a[0]+(b[0]-a[0])*f,a[1]+(b[1]-a[1])*f)); s+=step
    return out
def f(x): return f"{x:.1f}"
def P(pts, close=True):
    return "M"+" L".join(f"{f(x)},{f(y)}" for x,y in pts)+("Z" if close else "")
def smoothpath(pts, close=False):
    return P(cr(pts,8), close)

spine_ctrl=[(70,560),(170,480),(300,545),(440,520),(510,400),(440,280),(480,175),(590,125),(690,150),(780,160)]
sp=resample(cr(spine_ctrl,40),6)
N=len(sp)
def tang(i):
    a=sp[max(i-1,0)]; b=sp[min(i+1,N-1)]; dx,dy=b[0]-a[0],b[1]-a[1]; l=math.hypot(dx,dy); return dx/l,dy/l
def width(t):  # t 0 tail -> 1 head
    if t<0.7: return 3+33*math.sin(min(t/0.7,1)*math.pi/2)**1.3
    return 36-8*((t-0.7)/0.3)
L=[];R=[];info=[]
for i,p in enumerate(sp):
    t=i/(N-1); tx,ty=tang(i); nx,ny=ty,-tx  # n points "left" of travel
    w=width(t); L.append((p[0]+nx*w,p[1]+ny*w)); R.append((p[0]-nx*w,p[1]-ny*w)); info.append((p,(tx,ty),(nx,ny),w,t))
out=[]
G="#7a4a0c"; D="#4a2a04"; H="#ffe7a0"; B="#c8901e"; BELLY="#e9c063"
# body
body=L+R[::-1]
out.append(f'<path d="{P(body)}" fill="url(#bodyg)" stroke="{D}" stroke-width="3"/>')
# belly band along R side (inner 40% of width)
belly=[]
for (p,tv,nv,w,t) in info:
    belly.append((p[0]-nv[0]*w*0.25,p[1]-nv[1]*w*0.25))
bel=belly+R[::-1]
out.append(f'<path d="{P(bel)}" fill="{BELLY}" stroke="{D}" stroke-width="2"/>')
# belly plates
for i in range(3,N-6,3):
    p,tv,nv,w,t=info[i]
    a=(p[0]-nv[0]*w*0.25,p[1]-nv[1]*w*0.25); b=R[i]
    out.append(f'<path d="M{f(a[0])},{f(a[1])} L{f(b[0])},{f(b[1])}" stroke="{D}" stroke-width="1.6"/>')
# scales: crescents on the upper part
sc=[]
for i in range(4,N-8,4):
    p,tv,nv,w,t=info[i]
    rows=3 if w>15 else 1
    for r in range(rows):
        off=w*(0.9-0.38*r) - (0 if (i//4)%2==0 else w*0.19)
        if off< -w*0.2: continue
        c=(p[0]+nv[0]*off,p[1]+nv[1]*off); s=max(w*0.22,3)
        # arc opening toward head (tv), bulging toward tail
        a=(c[0]+nv[0]*s,c[1]+nv[1]*s); b=(c[0]-nv[0]*s,c[1]-nv[1]*s)
        sc.append(f'M{f(a[0])},{f(a[1])} A{f(s)},{f(s)} 0 0 0 {f(b[0])},{f(b[1])}')
out.append(f'<path d="{" ".join(sc)}" fill="none" stroke="{D}" stroke-width="1.6" stroke-linecap="round"/>')
# highlight line along top
hl=[(p[0]+nv[0]*w*0.7,p[1]+nv[1]*w*0.7) for (p,tv,nv,w,t) in info[5:N-10]]
out.append(f'<path d="{P(hl,False)}" fill="none" stroke="{H}" stroke-width="2.4" stroke-linecap="round" opacity=".8"/>')
# dorsal fins: spikes on L side, leaning back toward tail
fins=[]
for i in range(6,N-12,5):
    p,tv,nv,w,t=info[i]
    h=8+w*0.75
    a=L[i]; b=L[min(i+5,N-1)]
    tip=(a[0]+nv[0]*h-tv[0]*h*0.6, a[1]+nv[1]*h-tv[1]*h*0.6)
    fins.append(f'M{f(a[0])},{f(a[1])} Q{f((a[0]+tip[0])/2+tv[0]*h*.3)},{f((a[1]+tip[1])/2+tv[1]*h*.3)} {f(tip[0])},{f(tip[1])} Q{f((tip[0]+b[0])/2+nv[0]*h*.1)},{f((tip[1]+b[1])/2+nv[1]*h*.1)} {f(b[0])},{f(b[1])}Z')
out.insert(0,f'<path d="{" ".join(fins)}" fill="#b8361e" stroke="{D}" stroke-width="2" stroke-linejoin="round"/>')

def frame(i, flip=1):
    p,tv,nv,w,t=info[i]
    # local: x along tv, y along -nv (down = belly side) ; flip mirrors y
    def T(x,y): return (p[0]+tv[0]*x-nv[0]*y*flip, p[1]+tv[1]*x-nv[1]*y*flip)
    return T,w
def leg(i, ang, reach, s=1.0):
    T,w=frame(i)
    # leg from belly side going down/back
    pts=[(0,w*0.5),(-8*s,w+25*s),( -30*s+ang, w+55*s),(-20*s+ang,w+75*s)]
    hip=T(0,w*0.4); knee=T(*pts[1]); ankle=T(*pts[2]); foot=T(*pts[3])
    path=[]
    thick=11*s
    def seg(a,b,wa,wb):
        dx,dy=b[0]-a[0],b[1]-a[1]; l=math.hypot(dx,dy); nx,ny=-dy/l,dx/l
        return [(a[0]+nx*wa,a[1]+ny*wa),(b[0]+nx*wb,b[1]+ny*wb),(b[0]-nx*wb,b[1]-ny*wb),(a[0]-nx*wa,a[1]-ny*wa)]
    sv=[]
    sv.append(f'<path d="{P(seg(hip,knee,thick*1.3,thick))}" fill="url(#bodyg)" stroke="{D}" stroke-width="2.5" stroke-linejoin="round"/>')
    sv.append(f'<path d="{P(seg(knee,ankle,thick,thick*.7))}" fill="url(#bodyg)" stroke="{D}" stroke-width="2.5" stroke-linejoin="round"/>')
    sv.append(f'<circle cx="{f(knee[0])}" cy="{f(knee[1])}" r="{f(thick)}" fill="{B}" stroke="{D}" stroke-width="2.5"/>')
    # elbow flame tuft
    tv_=(knee[0]-hip[0],knee[1]-hip[1]); l=math.hypot(*tv_); ux,uy=tv_[0]/l,tv_[1]/l
    bx,by=-ux,-uy
    tuft=[]
    for k in range(3):
        a=(knee[0]+uy*thick*0.6,knee[1]-ux*thick*0.6)
        tip=(knee[0]+bx*(26+k*10)*s+uy*(14-k*9)*s, knee[1]+by*(26+k*10)*s-ux*(14-k*9)*s)
        tuft.append(f'M{f(knee[0])},{f(knee[1])} Q{f((a[0]+tip[0])/2)},{f((a[1]+tip[1])/2)} {f(tip[0])},{f(tip[1])}')
    sv.insert(0,f'<path d="{" ".join(tuft)}" fill="none" stroke="#b8361e" stroke-width="{f(5*s)}" stroke-linecap="round"/>')
    # claws: 4 curved talons spread from ankle
    dx,dy=ankle[0]-knee[0],ankle[1]-knee[1]; l=math.hypot(dx,dy); ux,uy=dx/l,dy/l
    base=math.atan2(uy,ux)
    for k,da in enumerate([-0.9,-0.3,0.3,0.9]):
        a=base+da; L1=24*s
        m=(ankle[0]+math.cos(a)*L1, ankle[1]+math.sin(a)*L1)
        a2=a+0.9; tip=(m[0]+math.cos(a2)*12*s, m[1]+math.sin(a2)*12*s)
        sv.append(f'<path d="M{f(ankle[0])},{f(ankle[1])} L{f(m[0])},{f(m[1])}" stroke="{D}" stroke-width="{f(9*s)}" stroke-linecap="round"/>')
        sv.append(f'<path d="M{f(ankle[0])},{f(ankle[1])} L{f(m[0])},{f(m[1])}" stroke="{B}" stroke-width="{f(5.5*s)}" stroke-linecap="round"/>')
        sv.append(f'<path d="M{f(m[0])},{f(m[1])} Q{f(m[0]+math.cos(a)*8*s)},{f(m[1]+math.sin(a)*8*s)} {f(tip[0])},{f(tip[1])}" fill="none" stroke="#fff4d0" stroke-width="{f(3.4*s)}" stroke-linecap="round"/>')
    return sv
legs=[]
legs+=leg(int(N*0.30),10,1,0.9)
legs+=leg(int(N*0.52),-10,1,1.0)
legs+=leg(int(N*0.78),0,1,1.0)
out=legs[:0]+out
back_legs=leg(int(N*0.33)+3,20,1,0.8)
# tail flame
p,tv,nv,w,t=info[0]
tail=[]
for k in range(4):
    ang=math.atan2(-tv[1],-tv[0])+(k-1.5)*0.45
    ln=40+12*(k%2)
    tip=(p[0]+math.cos(ang)*ln,p[1]+math.sin(ang)*ln)
    c=(p[0]+math.cos(ang+0.5)*ln*0.6,p[1]+math.sin(ang+0.5)*ln*0.6)
    tail.append(f'M{f(p[0])},{f(p[1])} Q{f(c[0])},{f(c[1])} {f(tip[0])},{f(tip[1])}')
tailsvg=f'<path d="{" ".join(tail)}" fill="none" stroke="#b8361e" stroke-width="7" stroke-linecap="round"/>'

# head in local frame at the last spine point
hp,htv,hnv,hw,_=info[-1]
ang=math.degrees(math.atan2(htv[1],htv[0]))
headinner=f'''
 <!-- mane -->
 <path d="M-10,-30 C-40,-70 -70,-60 -95,-80 C-70,-50 -60,-40 -50,-30 C-80,-40 -100,-20 -120,-30 C-95,-10 -70,-10 -50,-8 C-80,0 -95,20 -115,22 C-85,28 -60,18 -40,14 C-60,30 -70,50 -85,60 C-55,55 -35,40 -15,30 Z" fill="#b8361e" stroke="{D}" stroke-width="2.5" stroke-linejoin="round"/>
 <!-- antlers -->
 <path d="M30,-42 C10,-80 -30,-100 -75,-118 C-35,-108 -5,-95 12,-80 C0,-100 0,-118 8,-135 C14,-112 20,-96 32,-80 C38,-70 44,-58 46,-46 Z" fill="{B}" stroke="{D}" stroke-width="2.5" stroke-linejoin="round"/>
 <path d="M48,-44 C40,-70 22,-88 -10,-104 C24,-96 44,-82 60,-62 C64,-80 70,-92 82,-100 C76,-84 72,-68 66,-46 Z" fill="#e3b450" stroke="{D}" stroke-width="2.5" stroke-linejoin="round"/>
 <!-- lower jaw -->
 <path d="M10,26 C40,30 70,22 100,30 C120,34 140,34 152,44 C150,54 136,56 122,50 C96,46 60,50 30,46 Z" fill="url(#bodyg)" stroke="{D}" stroke-width="2.5" stroke-linejoin="round"/>
 <path d="M104,30 l6,-9 l4,10 l6,-8 l4,10 l6,-8 l3,9" fill="#fff8e0" stroke="{D}" stroke-width="1.5" stroke-linejoin="round"/>
 <!-- tongue -->
 <path d="M70,20 C100,16 130,24 150,18 C168,12 176,22 170,30 C178,22 166,32 160,24 C140,30 110,30 72,28 Z" fill="#c22a2a" stroke="{D}" stroke-width="1.8"/>
 <!-- skull / upper jaw -->
 <path d="M-12,-30 C10,-48 40,-56 66,-48 C86,-44 100,-34 128,-30 C142,-28 152,-34 162,-30 C176,-24 176,-6 164,0 C158,10 146,10 140,4 C120,8 100,12 80,14 C66,22 40,30 10,30 C0,30 -10,24 -14,18 Z" fill="url(#bodyg)" stroke="{D}" stroke-width="2.8" stroke-linejoin="round"/>
 <!-- upper teeth -->
 <path d="M96,11 l4,9 l5,-10 l4,9 l5,-10 l4,9 l5,-11 l4,9 l5,-11" fill="#fff8e0" stroke="{D}" stroke-width="1.5" stroke-linejoin="round"/>
 <!-- nose -->
 <path d="M150,-30 C164,-40 180,-30 176,-16 C172,-6 160,-8 158,-16" fill="#e3b450" stroke="{D}" stroke-width="2.4"/>
 <circle cx="166" cy="-18" r="3" fill="{D}"/>
 <!-- cheek swirl -->
 <path d="M30,10 C20,-4 34,-16 46,-8 C54,-2 48,10 40,6" fill="none" stroke="{D}" stroke-width="2.4" stroke-linecap="round"/>
 <path d="M-4,0 C10,4 18,14 14,26" fill="none" stroke="{D}" stroke-width="2"/>
 <!-- brow flame -->
 <path d="M54,-40 C70,-64 94,-60 108,-44 C96,-50 88,-46 92,-38 C80,-46 70,-44 62,-34 Z" fill="#b8361e" stroke="{D}" stroke-width="2" stroke-linejoin="round"/>
 <!-- eye -->
 <ellipse cx="84" cy="-28" rx="13" ry="9.5" fill="#fff6d6" stroke="{D}" stroke-width="2.4"/>
 <circle cx="88" cy="-28" r="5.5" fill="#1d1200"/>
 <circle cx="90" cy="-30" r="1.8" fill="#fff"/>
 <!-- highlight -->
 <path d="M20,-40 C50,-52 80,-46 100,-38" fill="none" stroke="{H}" stroke-width="2.4" stroke-linecap="round" opacity=".85"/>
 <!-- whiskers -->
 <path d="M160,-28 C190,-60 230,-60 250,-40 C268,-22 258,0 240,-4 C228,-8 232,-22 244,-20" fill="none" stroke="{D}" stroke-width="4.5" stroke-linecap="round"/>
 <path d="M160,-28 C190,-60 230,-60 250,-40 C268,-22 258,0 240,-4 C228,-8 232,-22 244,-20" fill="none" stroke="#e3b450" stroke-width="2" stroke-linecap="round"/>
 <path d="M150,4 C176,30 168,70 196,92 C214,106 236,96 230,80 C226,70 214,74 216,82" fill="none" stroke="{D}" stroke-width="4.5" stroke-linecap="round"/>
 <path d="M150,4 C176,30 168,70 196,92 C214,106 236,96 230,80 C226,70 214,74 216,82" fill="none" stroke="#e3b450" stroke-width="2" stroke-linecap="round"/>
 <!-- beard -->
 <path d="M40,46 C44,66 30,80 20,96 C40,84 54,74 60,52 C64,70 60,84 58,96 C72,80 76,64 76,48 Z" fill="#b8361e" stroke="{D}" stroke-width="2" stroke-linejoin="round"/>'''
head=f'<g transform="translate({f(hp[0])},{f(hp[1])}) rotate({f(ang)}) scale(1.15)">'+headinner+'</g>'
defs=f'''<defs><linearGradient id="bodyg" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#f3cf6a"/><stop offset=".55" stop-color="{B}"/><stop offset="1" stop-color="#8a5a12"/></linearGradient></defs>'''
svg=f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 -40 1100 730">{defs}<g>{"".join(back_legs)}{tailsvg}{"".join(out)}{"".join(legs[:0])}{head}</g></svg>'
# put legs after body? legs: front of body
svg=svg.replace('{LEGS}','')
open(sys.argv[1],'w').write(svg.replace('</g></svg>', "".join(legs)+'</g></svg>',0))
# legs drawn behind body except? simple: put legs before body
s=f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 -40 1100 730">{defs}<g>{"".join(back_legs)}{tailsvg}{"".join(legs)}{"".join(out)}{head}</g></svg>'
open(sys.argv[1],'w').write(s)

open(sys.argv[2],'w').write(f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="-130 -145 400 250">{defs}{headinner}</svg>')
