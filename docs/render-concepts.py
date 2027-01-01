from PIL import Image,ImageDraw,ImageFont
import math
from pathlib import Path
S=4
fontpath=Path('src/MauveBar/Assets/Fonts/Saira-Regular.ttf')
BG='#1e1e2d'; PANEL='#3b3954'; BORDER='#5a5673'; ACC='#cba6f7'; INK='#f0eef9'; MUT='#b5b2ca'; BAR='#3e4081'
def canvas(w,h):
 return Image.new('RGB',(w*S,h*S),BG)
def box(b):return tuple(round(v*S) for v in b)
def rect(d,b,fill,r=0,outline=None,stroke=1):d.rounded_rectangle(box(b),radius=round(r*S),fill=fill,outline=outline,width=max(1,round(stroke*S)))
def ell(d,b,fill=None,outline=None,stroke=1):d.ellipse(box(b),fill=fill,outline=outline,width=max(1,round(stroke*S)))
def ln(d,p,color=INK,w=2):d.line([(round(x*S),round(y*S)) for x,y in p],fill=color,width=max(1,round(w*S)),joint='curve')
def poly(d,p,c):d.polygon([(round(x*S),round(y*S)) for x,y in p],fill=c)
def tx(d,x,y,t,n,c=INK,anchor='lm'):d.text((round(x*S),round(y*S)),t,font=ImageFont.truetype(str(fontpath),round(n*S)),fill=c,anchor=anchor)
def icon(d,x,y,k,sz=1.5,c=INK):
 def p(*coords):return [(x+a*sz,y+b*sz) for a,b in coords]
 def L(*coords):ln(d,p(*coords),c,1.5*sz)
 if k=='repeat':
  L((-8,-2),(-8,-5),(-6,-6),(9,-6));L((4,-10),(9,-6),(4,-2));L((8,2),(8,5),(6,6),(-9,6));L((-4,2),(-9,6),(-4,10))
 elif k=='shuffle':
  L((-9,-5),(-6,-5),(-2,-1));L((2,2),(5,5),(9,5));L((6,2),(9,5),(6,8));L((-9,5),(-6,5),(5,-5),(9,-5));L((6,-8),(9,-5),(6,-2))
 elif k=='speaker':
  poly(d,p((-9,-3),(-6,-3),(-1,-7),(-1,7),(-6,3),(-9,3)),c)
  for r in [5,9]:
   d.arc(box((x-r*sz,y-r*sz,x+r*sz,y+r*sz)),-55,55,fill=c,width=round(1.5*sz*S))
 elif k=='pause':
  for a in [-4,1.5]:rect(d,(x+a*sz,y-6*sz,x+(a+2.7)*sz,y+6*sz),c,0)
 elif k=='play':poly(d,p((-4,-6),(6,0),(-4,6)),c)
 elif k=='prev':poly(d,p((5,-6),(-5,0),(5,6)),c);rect(d,(x-7*sz,y-6*sz,x-5.3*sz,y+6*sz),c)
 elif k=='next':poly(d,p((-5,-6),(5,0),(-5,6)),c);rect(d,(x+5.3*sz,y-6*sz,x+7*sz,y+6*sz),c)
def art(im,x,y,side,index,circular=False):
 # Original geometric artwork, no real cover art.
 colors=[('#8077aa','#d7c8e9','#2e294d'),('#525f98','#a6c4df','#363b6a'),('#916b83','#e5b7a0','#523a58'),('#518279','#c5d6b1','#2c4d54')]
 base,light,dark=colors[index%4]
 p=Image.new('RGB',(round(side*S),round(side*S)),base);q=ImageDraw.Draw(p);sz=p.width
 q.ellipse((sz*.23,sz*.08,sz*.75,sz*.59),fill=light)
 q.polygon([(0,sz*.86),(sz*.31,sz*.35),(sz*.49,sz*.7),(sz*.67,sz*.22),(sz,sz*.87),(sz,sz),(0,sz)],fill=dark)
 mask=Image.new('L',p.size);m=ImageDraw.Draw(mask)
 if circular:m.ellipse((0,0,sz-1,sz-1),fill=255)
 else:m.rounded_rectangle((0,0,sz-1,sz-1),radius=round(5*S),fill=255)
 im.paste(p,(round(x*S),round(y*S)),mask)
def ring(im,d,x,y,r,index=0,f=.69,sw=3):
 ell(d,(x-r,y-r,x+r,y+r),outline='#75718d',stroke=sw)
 art(im,x-r+sw*1.6,y-r+sw*1.6,2*r-sw*3.2,index,True)
 d.arc(box((x-r,y-r,x+r,y+r)),-90,-90+f*360,fill=ACC,width=round(sw*S))
 a=-math.pi/2+f*math.tau;ex=x+math.cos(a)*r;ey=y+math.sin(a)*r
 ell(d,(ex-sw,ey-sw,ex+sw,ey+sw),ACC)
def visual(d,x,y,w,h,kind=0):
 n=20
 values=[.18,.39,.78,.96,.80,.62,.34,.51,.36,.25,.32,.19,.25,.14,.12,.08,.14,.07,.07,.04]
 if kind in [0,2,5]:
  for i,v in enumerate(values):
   cx=x+(i+.5)*w/n;hi=max(2,v*h);wi=w/n*.55
   if kind==0:rect(d,(cx-wi/2,y-hi/2,cx+wi/2,y+hi/2),ACC,wi/2)
   else:
    rows=max(1,round(v*9))
    for j in range(rows):
     cy=y+(j-(rows-1)/2)*h/9 if kind==2 else y+h/2-(j+.5)*h/9
     if kind==2:
      rr=min(wi/2,h/9*.32);ell(d,(cx-rr,cy-rr,cx+rr,cy+rr),ACC)
     else:rect(d,(cx-wi/2,cy-2,cx+wi/2,cy+2),ACC,1)
 elif kind==7:
  for i in range(n):
   cx=x+(i+.5)*w/n;wi=w/n*.68
   rect(d,(cx-wi/2,y-h*.13,cx+wi/2,y+h*.13),ACC if i<14 else '#625c7e',wi/2)
 else:
  pp=[];qq=[]
  for i in range(121):
   u=i/120
   if kind==1 or kind==4:
    v=.12+.8*math.exp(-1.3*u)*abs(math.sin(u*13+1.1))
    yy=y+h/2-v*h if kind==1 else y-v*h/2
   elif kind==3:yy=y-(.45+.40*math.sin(math.pi*u))*math.sin(u*math.pi*19)*h/2
   else:yy=y+h/2-(.23+.6*abs(math.sin(u*7.9)*math.sin(u*19+.7)))*h
   pp.append((x+u*w,yy));qq.append((x+u*w,2*y-yy))
  ln(d,pp,ACC,3)
  if kind==4:ln(d,qq,ACC,3)
def widget(im,d,x,y):
 rect(d,(x,y,x+710,y+74),BAR,0)
 ring(im,d,x+37,y+37,28,0,.68,2.4)
 tx(d,x+77,y+28,'Midnight Lines',23);tx(d,x+77,y+53,'Demo Artist',17,MUT)
 prev=x+347;play=x+398;next=x+449
 for j,(cx,k) in enumerate([(prev,'prev'),(play,'pause'),(next,'next')]):
  ell(d,(cx-20,y+17,cx+20,y+57),outline=ACC if j==1 else '#9290b8',stroke=1.4)
  icon(d,cx,y+37,k,1.3)
 visual(d,x+485,y+37,216,49)
 return prev,play,next
# First concept, two independent overlay states using same bar.
im=canvas(790,526);d=ImageDraw.Draw(im)
tx(d,40,27,'Playlist e avanzamento',20)
x=40;y=256
px=x+9;py=62;pw=637;ph=183
rect(d,(px,py,px+pw,py+ph),PANEL,12,BORDER,1)
ring(im,d,px+112,py+79,63,0,.68,4)
tx(d,px+112,py+158,'2:46 / 4:29',21,INK,'mm')
# small favorite heart, independent from the seek ring
pts=[(px+199,py+30),(px+189,py+21),(px+189,py+16),(px+193,py+13),(px+199,py+17),(px+205,py+13),(px+209,py+16),(px+209,py+21)]
poly(d,pts,ACC)
ln(d,[(px+227,py+16),(px+227,py+ph-16)],BORDER,1)
for i,title in enumerate(['Late Night','On Repeat','Discoveries']):
 row=py+10+i*55
 if i==0:rect(d,(px+239,row,px+pw-10,row+51),'#52506b',7)
 art(im,px+249,row+5,41,i+1)
 tx(d,px+304,row+26,title,22)
 icon(d,px+pw-77,row+26,'shuffle',1.25,ACC if i==0 else INK)
 icon(d,px+pw-31,row+26,'play',1.3)
widget(im,d,x,y)
tx(d,40,363,'Controlli e volume',20)
x=40;y=438;prev=x+347;nxt=x+449;left=prev-26;right=x+710;top=y-58
rect(d,(left,top,right,y-9),PANEL,11,BORDER,1)
icon(d,prev,top+24,'repeat',1.3,ACC);icon(d,nxt,top+24,'shuffle',1.3)
icon(d,x+502,top+24,'speaker',1.25);sx=x+527;ex=x+649;ln(d,[(sx,top+24),(ex,top+24)],'#79768e',4)
knob=sx+(ex-sx)*.72;ln(d,[(sx,top+24),(knob,top+24)],ACC,4);ell(d,(knob-5,top+19,knob+5,top+29),ACC)
tx(d,x+681,top+24,'72%',18,INK,'mm')
widget(im,d,x,y)
im.resize((im.width//2,im.height//2),Image.Resampling.LANCZOS).save('docs/playlist-concept.png',optimize=True)
# Visualizer gallery, every style native 2x.
im=canvas(790,476);d=ImageDraw.Draw(im)
for i,name in enumerate(['Barre','Spettro continuo','Dot matrix','Forma d’onda','Spettro speculare','Segmenti LED','Impulso','Livello']):
 col=i%2;row=i//2;x=20+col*385;y=12+row*116
 tx(d,x+12,y+15,name,19)
 rect(d,(x+12,y+32,x+375,y+112),BAR,12)
 visual(d,x+30,y+72,327,55,i)
im.resize((im.width//2,im.height//2),Image.Resampling.LANCZOS).save('docs/visualizers-concept.png',optimize=True)
