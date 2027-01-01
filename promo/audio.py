import json, subprocess, numpy as np
from scipy.signal import butter, sosfilt, fftconvolve
from scipy.io import wavfile
SR=48000; J=json.loads(subprocess.check_output(['node','-e',"import('./src/timeline.js').then(m=>console.log(JSON.stringify({T:m.T,END:m.END})))"])); T=J['T']; END=J['END']; N=int(END*SR)
rng=np.random.default_rng(7); B=.6; BAR=2.4
dry=np.zeros((N+SR*4,2)); wet=np.zeros_like(dry)
def put(x,t,g=1,pan=0,send=0,bus=None):
    pan=max(-.9,min(.9,pan))
    i=int(t*SR)
    if x.ndim==1: x=np.stack([x*np.sqrt(.5*(1-pan)),x*np.sqrt(.5*(1+pan))],1)*1.2
    if i<0: x=x[-i:]; i=0
    for tgt,k in((dry if bus is None else bus,g),(wet,g*send)):
        n=min(len(x),len(tgt)-i)
        if k and n>0: tgt[i:i+n]+=x[:n]*k
tt=lambda d:np.arange(int(d*SR))/SR
def filt(x,f,kind='low',o=2): return sosfilt(butter(o,f,kind,fs=SR,output='sos'),x,axis=0)
noise=lambda d:rng.standard_normal(int(d*SR))
hz=lambda m:440*2**((m-69)/12)
def env(t,a,d): return np.minimum(1,t/a)*np.exp(-np.maximum(0,t-a)/d)
# ---- instruments
def rhodes(m,d,v=.8):
    t=tt(d+.5); f=hz(m); o=0
    for det,p in((1,0),(1.0018,.7)):
        mod=np.sin(2*np.pi*f*det*t)*(.9*v*np.exp(-t/.5)+.15); tine=np.sin(2*np.pi*f*7.0*t)*.22*v*np.exp(-t/.09)
        o=o+np.sin(2*np.pi*f*det*t+mod+tine+p)
    e=np.minimum(1,t/.004)*np.exp(-t/(1.5-.006*(m-48)))*np.where(t<d,1,np.exp(-(t-d)/.09))
    return o*e*(1+.14*np.sin(2*np.pi*4.6*t))*.16
def bass(m,d):
    t=tt(d+.1); f=hz(m); x=np.sin(2*np.pi*f*t)+.6*np.sin(4*np.pi*f*t)*np.exp(-t/.3)+.3*np.sin(6*np.pi*f*t)*np.exp(-t/.16)+.14*np.sin(8*np.pi*f*t)*np.exp(-t/.09)
    return np.tanh(x*1.2)*np.minimum(1,t/.006)*np.exp(-t/1.1)*np.where(t<d,1,np.exp(-(t-d)/.03))*.34
def kalimba(m,v=1):
    t=tt(.9); f=hz(m); return (np.sin(2*np.pi*f*t)*np.exp(-t/.28)+.35*np.sin(2*np.pi*f*2.01*t)*np.exp(-t/.10)+.22*np.sin(2*np.pi*f*5.4*t)*np.exp(-t/.035))*np.minimum(1,t/.002)*.3*v
def kick():
    t=tt(.32); return np.tanh(np.sin(2*np.pi*(48*t+ (150-48)*.028*(1-np.exp(-t/.028))))*np.exp(-t/.13)*1.5)*.75+filt(noise(.32),3000)*np.exp(-t/.004)*.12
def snare():
    t=tt(.24); return filt(noise(.24),(900,6500),'band')*np.exp(-t/.055)*.34+np.sin(2*np.pi*190*t)*np.exp(-t/.05)*.28
def hat(op=False):
    d=.16 if op else .06; t=tt(d); return filt(noise(d),7500,'high')*np.exp(-t/(.05 if op else .016))*.16
# ---- the groove, written forwards
CH=[([50],[65,69,72,76]),([43],[65,69,71,76]),([48],[64,67,71,74]),([45],[64,67,73,76])]   # Dm9 G13 Cmaj9 A7
MEL=[[(0,81),(.75,79),(1.5,76),(2.5,77),(3.25,76)],[(.5,74),(1.5,76),(2.25,71),(3,74)],[(0,79),(.75,76),(1.5,74),(2.5,76),(3.25,79)],[(.5,81),(1.5,79),(2.25,76),(3,73)]]
def groove(bars,start=0,drums=True,mel=True):
    o=np.zeros((int(bars*BAR*SR)+SR,2)); sw=.05
    for b in range(bars):
        r,c=CH[(b+start)%4]; t0=b*BAR
        for beat,d in((0,1.0),(1.5,.55),(2.75,.9)):
            for i,m in enumerate(c): put(rhodes(m,d*B,.55+.2*(beat==0)),t0+beat*B+i*.007,.55,(-.35+.23*i),.22,o)
        for beat,iv,d in((0,0,.9),(1.75,0,.3),(2.5,7 if r[0]<48 else -5,.5),(3.5,-1 if b%2 else 2,.35)): put(bass(r[0]-12+iv,d*B),t0+beat*B,.62,0,0,o)
        if drums:
            for beat in(0,1.75,2.5): put(kick(),t0+beat*B,.72,0,.02,o)
            for beat in(1,3): put(snare(),t0+beat*B,.62,.05,.14,o)
            for e in range(8): put(hat(e==7),t0+e*.5*B+(sw*B if e%2 else 0),.55+.3*(e%2==0),.3,.03,o)
        if mel:
            for beat,m in MEL[(b+start)%4]: put(kalimba(m,.8),t0+beat*B,.34,-.2,.35,o)
    return o[:int(bars*BAR*SR)]
def fade(x,a=.004,b=.01):
    n,m=int(a*SR),int(b*SR); x=x.copy(); x[:n]*=np.linspace(0,1,n)[:,None]; x[-m:]*=np.linspace(1,0,m)[:,None]; return x
# 1. wrong way round: the same tune, played backwards, until you look up
back=groove(2,2)[::-1]; back=filt(back,3600); stop=int((T['reveal']-.28)*SR); x=back[:stop]
tail=back[stop:stop+int(.5*SR)]; k=int(.34*SR); rate=np.linspace(1,0,k)**1.3; idx=np.cumsum(rate); warp=np.stack([np.interp(idx,np.arange(len(tail)),tail[:,c]) for c in(0,1)],1)*np.linspace(1,.2,k)[:,None]
put(fade(np.concatenate([x,warp]),.05,.02)*np.interp(np.arange(len(x)+len(warp))/SR,[0,2.2,2.5,9],[1,1,.66,.66])[:,None],0,.62,send=0)
# 2. flipped: it finally plays forwards
a=T['cutIn']; put(fade(groove(3,0)[:int((a-9.6)*SR)],.004,.02),9.6,.8)
rv=groove(1,3)[:int(.55*SR)][::-1]; put(fade(filt(rv,2200),.01,.01),a,.5)
put(fade(groove(3,1),.004,.15),16.8,.8)
# 3. the cup: slow chords
for t0,(r,c),d in((24.0,([50],[65,69,72,76]),1.5),(25.2,([43],[65,69,71,76]),.6),(25.8,([43],[63,68,71,77]),.6),(26.4,([48],[64,67,71,74,79]),2.6)):
    for i,m in enumerate(c): put(rhodes(m,d,.6),t0+i*.018,.62,-.4+.2*i,.4)
    put(bass(r[0]-12,d),t0,.62)
for i,m in enumerate([72,76,79,83,86]): put(kalimba(m,.8),26.4+i*.11,.34,-.3+.15*i,.6)
# ---- sounds
def thock(low=1.,v=1.):
    d=.16;t=tt(d); p=low*rng.uniform(.94,1.06)
    dn=filt(noise(d),(1500*p,5200*p),'band')*np.exp(-t/.0045)*.9+np.sin(2*np.pi*(235*p*t+ .6*np.exp(-t/.01)))*np.exp(-t/.017)*.55+filt(noise(d),620*p)*np.exp(-t/.014)*1.1
    i=int(.085*SR); up=filt(noise(d),(2600*p,7500),'band')*np.exp(-t/.0028)*.28; dn[i:]+=up[:len(dn)-i]; return dn*v
for k in T['type1']+T['type2']+T['type3']: put(thock(.68 if k['key']==' ' else 1,1),k['t'],.5 if k in T['type1'] else .32,rng.uniform(-.25,.25),.07)
def bigtap():
    d=.5;t=tt(d); return thock(.55,1.5).tolist()+[0]*(int(d*SR)-int(.16*SR)), np.sin(2*np.pi*(58*t+60*.03*(1-np.exp(-t/.03))))*np.exp(-t/.12)*.9
for t0 in T['tap1']+T['tap2']:
    c,s=bigtap(); put(np.array(c),t0,.62,0,.18); put(s,t0,.62,0,.05)
put(thock(.7,1.2),T['send'],.4,.2,.1)
def ding(ms,g=.3):
    for i,m in enumerate(ms):
        t=tt(.8); put((np.sin(2*np.pi*hz(m)*t)+.3*np.sin(4*np.pi*hz(m)*t))*np.minimum(1,t/.003)*np.exp(-t/.16)*.4,DT+i*.085,g,.25,.3)
DT=T['ding1']; ding([81,86],.42); DT=T['ding2']; ding([81,86],.55); DT=T['send']+.35; ding([91],.16)
def whoosh(d,f0,f1,peak=.6):
    n=int(d*SR); x=noise(d); o=np.zeros(n); blk=512; st=None
    from scipy.signal import sosfilt_zi
    z=None
    for i in range(0,n,blk):
        k=i/n; f=f0*(f1/f0)**k; sos=butter(2,(f*.6,min(f*1.6,20000)),'band',fs=SR,output='sos')
        if z is None: z=np.zeros((sos.shape[0],2))
        o[i:i+blk],z=sosfilt(sos,x[i:i+blk],zi=z)
    k=np.arange(n)/n; return o*np.where(k<peak,(k/peak)**2,((1-k)/(1-peak))**1.5)
def pour(d):  # milk: a rush with bubbles rising in pitch
    o=whoosh(d,350,2600,.7)*1.1; t=0
    while t<d-.08:
        L=.05;q=tt(L);f=rng.uniform(420,900)*(1+1.1*t/d); b=np.sin(2*np.pi*(f*q+f*3*q*q))*np.exp(-q/.014)*rng.uniform(.1,.4); i=int(t*SR); o[i:i+len(b)]+=b; t+=rng.uniform(.008,.04)
    return o
put(pour(.95),T['wave1']-.05,.55,-.2,.25); put(pour(.9),T['wave2']-.05,.4,-.2,.2)
for a,b,g in((1.72,2.4,.22),(4.45,5.0,.3),(7.42,8.0,.26),(T['swipe1'][0]-.05,T['swipe1'][1],.2),(T['swipe2'][0]-.05,T['swipe2'][1],.2),(T['cup'][0],T['cup'][1],.32)): put(whoosh(b-a+.1,500,1500,.5),a-.03,g,.1,.1)
put(whoosh(.35,700,3800,.5),T['send']+.03,.2,.1,.1)
# the sour little chord when you look up
for m in(53,54,60): put(rhodes(m,1.3,.9),T['reveal']+.28,.5,0,.5)
def thud(v=1): t=tt(.4); return (np.sin(2*np.pi*(62*t+50*.025*(1-np.exp(-t/.025))))*np.exp(-t/.1)+filt(noise(.4),900)*np.exp(-t/.012)*.5)*v
for t0,g in((T['cap1'][0]+.12,.6),(T['cap2'][0]+.12,.75),(T['tapCap'][0]+.1,.35),(T['tag']+.12,.35)): put(thud(),t0,g,0,.25)
# every letter that flips plays a note
sc=[62,65,67,69,72,74,77,79,81,84,86,89,91,93,96,98,101,103]
def run(f,xs,g):
    for j,(x) in enumerate(sorted(xs)): fr=min(1,max(0,(x+7)/14)); put(kalimba(sc[min(j,17)]+0,1),f[0]+(f[1]-f[0])*(fr*.42+.29),g,-.5+x/12,.4)
run(T['flip1'],np.linspace(-6.3,-.7,12),.42); run(T['flip2'],np.linspace(-4,5,18),.3)
# the cup lands, steam, then a pen of milk
t=tt(1.2); put(sum(np.sin(2*np.pi*f*t)*np.exp(-t/d)*a for f,d,a in((2150,.22,.5),(3480,.14,.35),(5230,.08,.25),(1240,.1,.2)))*np.minimum(1,t/.001),T['cup'][1]-.12,.16,.2,.4)
f0,f1=T['foam']; put(filt(whoosh(f1-f0,2600,5200,.35),1200,'high'),f0,.16,.1,.3)
room=filt(noise(END),420)*.010; put(room,0,1)
# ---- room and master
n=int(1.1*SR); ir=np.stack([rng.standard_normal(n),rng.standard_normal(n)],1)*np.exp(-np.arange(n)/SR/.26)[:,None]; ir=filt(filt(ir,5200),250,'high'); ir/=np.sqrt((ir**2).sum(0))
rev=np.stack([fftconvolve(wet[:,c],ir[:,c])[:len(dry)] for c in(0,1)],1)
m=filt(dry+rev*.55,28,'high')[:N]
m=m-.36*filt(m,115,'low',1)+.75*filt(m,2300,'high',1)+.35*filt(m,7000,'high',1)   # open up the top so it carries on a phone speaker
# gentle bus compression
lv=np.sqrt(filt((m**2).mean(1),6,'low',1).clip(1e-9)); m=m*(np.minimum(1,(.16/np.maximum(lv,1e-6))**.35))[:,None]
m=np.tanh(m*1.5)/1.5; m[-int(.35*SR):]*=np.linspace(1,0,int(.35*SR))[:,None]; m*=.84/np.abs(m).max()
wavfile.write('audio.wav',SR,(m*32767).astype(np.int16))
for a in np.arange(0,END,2.4): s=m[int(a*SR):int((a+2.4)*SR)]; print(f'{a:5.1f}s rms {20*np.log10(np.sqrt((s**2).mean())+1e-9):6.1f} peak {np.abs(s).max():.2f}')
