import math, random
def cr(pts, n=24):
    out=[]; P=[pts[0]]+pts+[pts[-1]]
    for i in range(1,len(P)-2):
        p0,p1,p2,p3=P[i-1],P[i],P[i+1],P[i+2]
        for k in range(n):
            t=k/n; t2=t*t; t3=t2*t
            out.append(tuple(0.5*((2*p1[j])+(-p0[j]+p2[j])*t+(2*p0[j]-5*p1[j]+4*p2[j]-p3[j])*t2+(-p0[j]+3*p1[j]-3*p2[j]+p3[j])*t3) for j in (0,1)))
    out.append(tuple(pts[-1])); return out
def resample(pl, step):
    d=[0]
    for a,b in zip(pl,pl[1:]): d.append(d[-1]+math.dist(a,b))
    L=d[-1]; out=[]; s=0; i=0
    while s<=L:
        while d[i+1]<s: i+=1
        f=(s-d[i])/max(d[i+1]-d[i],1e-9); a,b=pl[i],pl[i+1]
        out.append((a[0]+(b[0]-a[0])*f,a[1]+(b[1]-a[1])*f)); s+=step
    return out
def spine(ctrl, step=5): return resample(cr(ctrl,40),step)
def frames(sp):
    N=len(sp); out=[]
    for i,p in enumerate(sp):
        a=sp[max(i-1,0)]; b=sp[min(i+1,N-1)]; dx,dy=b[0]-a[0],b[1]-a[1]; l=math.hypot(dx,dy) or 1
        out.append((p,(dx/l,dy/l),(dy/l,-dx/l),i/(N-1)))
    return out
def f(x): return f"{x:.1f}"
def P(pts, close=True): return "M"+" L".join(f"{f(x)},{f(y)}" for x,y in pts)+("Z" if close else "")
def ribbon(sp, wfun, jitter=0, seed=1, side=(1,1)):
    rnd=random.Random(seed); L=[];R=[]
    for (p,t,n,u) in frames(sp):
        w=wfun(u); j1=rnd.uniform(-jitter,jitter); j2=rnd.uniform(-jitter,jitter)
        L.append((p[0]+n[0]*(w*side[0]+j1),p[1]+n[1]*(w*side[0]+j1))); R.append((p[0]-n[0]*(w*side[1]+j2),p[1]-n[1]*(w*side[1]+j2)))
    return L+R[::-1]
def offset(sp, d):
    return [(p[0]+n[0]*d,p[1]+n[1]*d) for (p,t,n,u) in frames(sp)]
