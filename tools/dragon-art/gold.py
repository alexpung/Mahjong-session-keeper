# The sculpted gold dragon on the win screen: python3 gold.py ../../src/MahjongSessionKeeper.App/wwwroot/img/dragon.svg
# The alert card uses the same drawing cropped to the head (viewBox="740 -20 600 460").
import sys, math
from lib import *
D="#4a2a02"
defs='''<defs>
<linearGradient id="gb" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fff2b0"/><stop offset=".25" stop-color="#f4c84a"/><stop offset=".6" stop-color="#c98a14"/><stop offset="1" stop-color="#7a4a06"/></linearGradient>
<linearGradient id="gl" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#ffe9a0"/><stop offset=".5" stop-color="#e0a62a"/><stop offset="1" stop-color="#8a5508"/></linearGradient>
<radialGradient id="sc" cx=".5" cy=".25" r=".85"><stop offset="0" stop-color="#fff6c8"/><stop offset=".35" stop-color="#f2c445"/><stop offset=".8" stop-color="#b87a10"/><stop offset="1" stop-color="#6e4204"/></radialGradient>
<radialGradient id="bp" cx=".5" cy=".3" r=".8"><stop offset="0" stop-color="#fff3c0"/><stop offset=".6" stop-color="#e8b847"/><stop offset="1" stop-color="#9a6410"/></radialGradient>
<filter id="sculpt" x="-10%" y="-10%" width="120%" height="120%">
 <feGaussianBlur in="SourceAlpha" stdDeviation="5" result="b"/>
 <feDiffuseLighting in="b" surfaceScale="7" diffuseConstant="1.05" lighting-color="#ffffff" result="d"><feDistantLight azimuth="235" elevation="48"/></feDiffuseLighting>
 <feSpecularLighting in="b" surfaceScale="7" specularConstant="0.9" specularExponent="22" lighting-color="#fff6d0" result="s"><feDistantLight azimuth="235" elevation="48"/></feSpecularLighting>
 <feComposite in="SourceGraphic" in2="d" operator="arithmetic" k1="1.25" k2="0" k3="0" k4="0" result="lit"/>
 <feComposite in="s" in2="SourceAlpha" operator="in" result="s2"/>
 <feComposite in="lit" in2="s2" operator="arithmetic" k1="0" k2="1" k3="0.75" k4="0" result="m"/>
 <feComposite in="m" in2="SourceAlpha" operator="in"/>
</filter>
<filter id="shadow" x="-20%" y="-20%" width="140%" height="160%"><feGaussianBlur stdDeviation="10"/></filter>
</defs>'''
ctrl=[(1040,560),(930,625),(760,650),(560,620),(360,560),(240,420),(290,230),(450,140),(590,190),(640,330),(720,450),(830,440),(900,340),(950,250)]
sp=spine(ctrl,4); fr=frames(sp); N=len(sp)
def w(u):
    if u<0.3: return 4+44*(u/0.3)**0.8
    if u<0.75: return 48+6*math.sin((u-0.3)/0.45*math.pi)
    return 48-14*(u-0.75)/0.25
def leg(hip, knee, ankle, s=1.0, far=False):
    g=[]
    fill="url(#gl)"
    # thigh/shin as tapered ribbons
    th=ribbon(spine([hip,((hip[0]+knee[0])/2-8,(hip[1]+knee[1])/2),knee],3), lambda u: (44-20*u)*s)
    sh=ribbon(spine([knee,ankle],3), lambda u: (28-10*u)*s)
    g.append(f'<path d="{P(sh)}" fill="{fill}" stroke="{D}" stroke-width="2.5" stroke-linejoin="round"/>')
    mx,my=(hip[0]+knee[0])/2,(hip[1]+knee[1])/2; la=math.degrees(math.atan2(knee[1]-hip[1],knee[0]-hip[0])); ll=math.dist(hip,knee)
    g.append(f'<ellipse cx="{f(mx)}" cy="{f(my)}" rx="{f(ll*0.62)}" ry="{f(30*s)}" transform="rotate({f(la)} {f(mx)} {f(my)})" fill="{fill}" stroke="{D}" stroke-width="2.5"/>')
    g.append(f'<path d="M{f(mx-8)},{f(my-14)} q14,6 18,22 M{f(mx+4)},{f(my-20)} q12,8 12,24" fill="none" stroke="{D}" stroke-width="1.6" opacity=".6"/>')
    # foot with 4 claws spread on the ground
    for k,dx in enumerate((-34,-12,12,34)):
        toe=(ankle[0]+dx*s, ankle[1]+26*s)
        g.append(f'<path d="M{f(ankle[0])},{f(ankle[1]-6*s)} Q{f(ankle[0]+dx*0.6*s)},{f(ankle[1]+4*s)} {f(toe[0])},{f(toe[1])}" fill="none" stroke="{D}" stroke-width="{f(15*s)}" stroke-linecap="round"/>')
        g.append(f'<path d="M{f(ankle[0])},{f(ankle[1]-6*s)} Q{f(ankle[0]+dx*0.6*s)},{f(ankle[1]+4*s)} {f(toe[0])},{f(toe[1])}" fill="none" stroke="url(#gl)" stroke-width="{f(10*s)}" stroke-linecap="round"/>')
        cl=(toe[0]+(8 if dx>0 else -8)*s+dx*0.25*s, toe[1]+6*s)
        g.append(f'<path d="M{f(toe[0]-4*s)},{f(toe[1]-2*s)} Q{f(toe[0]+dx*0.3*s)},{f(toe[1]-4*s)} {f(cl[0])},{f(cl[1])} Q{f(toe[0]+dx*0.05*s)},{f(toe[1]+3*s)} {f(toe[0]-4*s)},{f(toe[1]+4*s)}Z" fill="#fff1b8" stroke="{D}" stroke-width="1.5"/>')
    # elbow tuft
    for k in range(3):
        a=(knee[0]-6, knee[1]-4); tip=(knee[0]-40-k*12, knee[1]-10+k*14)
        g.append(f'<path d="M{f(a[0])},{f(a[1]-8)} Q{f(tip[0]+14)},{f(tip[1]-8)} {f(tip[0])},{f(tip[1])} Q{f(tip[0]+20)},{f(tip[1]+4)} {f(a[0])},{f(a[1]+8)}Z" fill="url(#gl)" stroke="{D}" stroke-width="1.8"/>')
    return f'<g filter="url(#sculpt)"{" opacity=\"0.9\"" if far else ""}>'+"".join(g)+'</g>'
def at(u, r):
    p,t,n,_=fr[int(u*(N-1))]; ww=w(u); return (p[0]-n[0]*ww*r, p[1]-n[1]*ww*r)
legs_far=[leg((390,545),(440,585),(430,640),0.85,True), leg((760,470),(800,560),(790,640),0.85,True)]
legs_near=[leg((330,520),(270,585),(290,642),1.0), leg((705,470),(660,560),(680,642),1.0)]
sp_paths=[]
for i in range(int(N*0.05),int(N*0.93),7):
    p,t,n,u=fr[i]; ww=w(u)
    a=(p[0]+n[0]*ww*0.85,p[1]+n[1]*ww*0.85); h=10+ww*0.85
    tip=(a[0]+n[0]*h-t[0]*h*0.75,a[1]+n[1]*h-t[1]*h*0.75)
    j=min(i+7,N-1); pb,tb,nb,ub=fr[j]; b=(pb[0]+nb[0]*w(ub)*0.85,pb[1]+nb[1]*w(ub)*0.85)
    c1=((a[0]+tip[0])/2+t[0]*h*0.25,(a[1]+tip[1])/2+t[1]*h*0.25)
    sp_paths.append(f'<path d="M{f(a[0])},{f(a[1])} Q{f(c1[0])},{f(c1[1])} {f(tip[0])},{f(tip[1])} Q{f((tip[0]+b[0])/2+n[0]*4)},{f((tip[1]+b[1])/2+n[1]*4)} {f(b[0])},{f(b[1])}Z" fill="url(#gl)" stroke="{D}" stroke-width="2"/>')
spines='<g filter="url(#sculpt)">'+"".join(sp_paths)+'</g>'
body=f'<path d="{P(ribbon(sp,w))}" fill="url(#gb)" stroke="{D}" stroke-width="3"/>'
bel_in=[(p[0]-n[0]*w(u)*0.35,p[1]-n[1]*w(u)*0.35) for (p,t,n,u) in fr]
bel_out=[(p[0]-n[0]*w(u)*0.98,p[1]-n[1]*w(u)*0.98) for (p,t,n,u) in fr]
plates=[]
for i in range(int(N*0.04),N-6,5):
    j=i+5
    quad=[bel_in[i],bel_in[j],bel_out[j],bel_out[i]]
    plates.append(f'<path d="{P(quad)}" fill="url(#bp)" stroke="{D}" stroke-width="1.6" stroke-linejoin="round"/>')
scales=[]
step=4
for i in range(int(N*0.03),N-3,step):
    p,t,n,u=fr[i]; ww=w(u); r_=max(ww*0.25,3.5)
    k=0
    off=-0.32+(0.5 if (i//step)%2 else 0)*0.34
    while off<0.9:
        c=(p[0]+n[0]*ww*off,p[1]+n[1]*ww*off)
        scales.append(f'<circle cx="{f(c[0])}" cy="{f(c[1])}" r="{f(r_)}" fill="url(#sc)" stroke="{D}" stroke-width="1.1"/>')
        off+=0.34
bodyg=f'<g filter="url(#sculpt)">{body}{"".join(scales)}{"".join(plates)}</g>'
p,t,n,u=fr[0]
tf=[]
for k in range(5):
    ang=math.atan2(-t[1],-t[0])+(k-2)*0.35; ln=60+15*(k%2)
    tip=(p[0]+math.cos(ang)*ln,p[1]+math.sin(ang)*ln); c=(p[0]+math.cos(ang+0.35)*ln*0.6,p[1]+math.sin(ang+0.35)*ln*0.6)
    tf.append(f'<path d="M{f(p[0])},{f(p[1]-6)} Q{f(c[0])},{f(c[1])} {f(tip[0])},{f(tip[1])} Q{f(c[0]+6)},{f(c[1]+10)} {f(p[0])},{f(p[1]+6)}Z" fill="url(#gl)" stroke="{D}" stroke-width="1.8"/>')
tailg='<g filter="url(#sculpt)">'+"".join(tf)+'</g>'
hp,ht,hn,_=fr[-1]; ang=math.degrees(math.atan2(ht[1],ht[0]))+55
from head import head_inner, EXTRA_DEFS
head=f'''<g transform="translate({f(hp[0]-ht[0]*14)},{f(hp[1]-ht[1]*14)}) rotate({f(ang)}) scale(1.6)">'''+head_inner()+'</g>'
ground='<ellipse cx="620" cy="655" rx="470" ry="22" fill="#3a2000" opacity=".35" filter="url(#shadow)"/>'
svg=f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="60 0 1280 700">{defs.replace("</defs>",EXTRA_DEFS+"</defs>")}{ground}{"".join(legs_far)}{tailg}{spines}{bodyg}{"".join(legs_near)}{head}</svg>'
open(sys.argv[1],'w').write(svg)
