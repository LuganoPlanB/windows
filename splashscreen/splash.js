/** Plan B | Touch. Splash.ps1 supplies playback settings. */
set_fps(fps);
const desktop = new ImageLayer("desktop.png");
const W = get_width(), H = get_height(), S = Math.min(W/1440,H/900);
const optimized=live && !draft;
const edges = new ImageLayer(optimized ? "touch-edges.png" : draft ? "analysis.png" : "desktop.png");
if(!optimized) edges.add_filter(new Filter("builtin:sobel"));
const scale = draft ? Math.min(1,Math.sqrt(150000/(W*H))) : 1;
const aw=Math.round(W*scale), ah=Math.round(H*scale);
const art = new VectorLayer(aw,ah);
const glow=optimized ? new VectorLayer(Math.max(1,Math.round(W/3)),Math.round(H/3)) : null;
for (const layer of [desktop,edges,glow,art]) {
    if (!layer) continue;
    if (!add_layer(layer)) throw Error("Cannot attach layer");
    layer.start();
}
const cyan=0x40eafe, gold=0xffac47, ice=0xe6ffff, night=0x020914;
if(draft || glow) (glow || art).place({x:0,y:0,width:W,height:H,opacity:1},"stretch");
const mix=(a,b,p)=>a+(b-a)*p;
const clamp=x=>Math.max(0,Math.min(x,1));
const rgba=(rgb,a)=>(rgb*256+Math.round(255*clamp(a)))>>>0;

/** Sample native brightness and Sobel strength once, retaining only the trace grid. */
function sampleDesktop(image) {
    const {width,height,luma,strength}=image.analyze({maxRegions:0,maxPoints:0});
    const brightness=new Uint8Array(128*40), detail=new Uint8Array(128*40);
    for(let row=0;row<40;row++) {
        for(let col=0;col<128;col++) {
            let sum=0, peak=0;
            for(let y=0;y<4;y++) {
                const offset=Math.floor((row+(y+.5)/4)*height/40)*width;
                for(let x=0;x<4;x++) {
                    const i=offset+Math.floor((col+(x+.5)/4)*width/128);
                    sum+=luma[i];
                    peak=Math.max(peak,strength[i]);
                }
            }
            const k=row*128+col;
            brightness[k]=Math.round(sum/16);
            detail[k]=peak;
        }
    }
    return {brightness,detail};
}
const {brightness:luma,detail}=sampleDesktop(desktop);

/** Smoothstep with stationary endpoints. */
function ease(t,a,b) {
    const p=clamp((t-a)/(b-a));
    return p*p*(3-2*p);
}

/** Draw open polylines for the lettering and band boundaries. */
function stroke(g,points,c,a,w) {
    if (a<=0 || points.length<4) return;
    g.color(rgba(c,a));
    g.lineWidth=w;
    g.beginPath();
    g.moveTo(points[0],points[1]);
    for(let i=2;i<points.length;i+=2) g.lineTo(points[i],points[i+1]);
    g.stroke();
}

function light(g,x,y,r,c,a) {
    if(a<=0) return;
    g.beginRadialGradient(x,y,0,x,y,r);
    g.addGradientStop(0,rgba(c,a));
    g.addGradientStop(.38,rgba(c,a*.32));
    g.addGradientStop(1,rgba(c,0));
    g.useGradient();
    g.fillRect(x-r,y-r,2*r,2*r);
}

/** Scan the desktop, marking local changes of luminance. */
function scan(g,t,soft) {
    const p=ease(t,0,2.5), x=p*W, a=ease(t,0,.35)*(1-ease(t,2,2.6));
    if(!a) return;
    for(let i=0;i<128;i++) {
        const d=x-W*(i+.5)/128;
        if(d<0 || d>W*.28) continue;
        for(let j=0;j<40;j++) {
            const k=j*128+i, contrast=detail[k];
            if(contrast<12) continue;
            g.color(rgba(contrast>60?gold:cyan,a*(1-d/(W*.28))*.7));
            g.fillRect(x-d,H*j/40,Math.min(contrast*.17,12)*S,3*S);
        }
    }
    light(soft,x,H*.5,H*.75,cyan,a*.24);
    for(const w of [48,15,4,1]) {
        g.color(rgba(w===1?ice:cyan,a*1.1/Math.sqrt(w)));
        g.fillRect(x-w*S,0,w*S,H);
    }
}

/** Recurve the sampled traces into a tilted fingertip with broken spiral ridges. */
function traces(g,t,soft) {

    const pulse=Math.exp(-Math.pow((t-5.5)*5,2));
    const focus=ease(t,2.3,4.7)*(1-ease(t,6.4,8));
    const cx=W/2, cy=H/2-48*S*focus;
    light(soft,cx,cy,450*S,cyan,.14*focus);
    light(soft,cx,cy,240*S,gold,(.17+.24*pulse)*focus);
    for(let j=0;j<40;j++) {
        const v=(j+.5)/40, n=j%20, side=j<20?-1:1;
        const delay=n*.029, curl=ease(t,2+delay,4.32+delay);
        const release=ease(t,6.05+delay,7.86+delay);
        const a=ease(t,.3+v*.45,1.8+v*.45)*(1-ease(t,7.4+delay,8.28+delay));
        if(!a) continue;
        const radius=4+n*7.9;
        const path=g.path();
        // Preserve the tight curls. Fully released ridges are straight lines.
        const step=!live ? 1 : release===1 ? 128 : release>.55 ? 4 : draft || curl<.7 ? 2 : 1;
        for(let i=0;i<=128;i+=step) {
            const u=i/128, k=j*128+Math.min(i,127);
            const signal=(luma[k]-luma[j*128+Math.max(0,i-2)])*.54;
            const y=H*v+S*(signal+12*Math.sin(10*u+v*5-t*3));
            const turn=u*(1-.055*focus*(n%4===0?1:0));
            const angle=Math.PI*(turn-1)+.26+n*.041+(side>0?Math.PI:0);
            const r=(radius+7.9*(turn+(side>0?1:0))/2)*(1+pulse*.025);
            const dx=r*Math.cos(angle), dy=1.23*r*Math.sin(angle);
            const fx=cx+S*(dx+.25*dy+12*Math.sin(dy/55)-.0006*dy*dy);
            const fy=cy+S*(dy-.21*dx+8*Math.sin(dx/39+n*.09));
            const target=side<0?27: H-37;
            const fan=side*(19-n)*4*S*Math.sin(Math.PI*release);
            const x=mix(mix(u*W,fx,curl),u*W,release);
            const py=mix(mix(y,fy,curl),target+fan,release);
            if(i===0) path.moveTo(x,py);
            else path.lineTo(x,py);
        }
        const heat=ease(t,3.55+n*.045,4.28+n*.045)*(1-release);
        const c=(Math.round(mix(64,255,heat))<<16) |
                (Math.round(mix(234,172,heat))<<8) | Math.round(mix(254,71,heat));
        const power=a*(.38+.55*curl)*(1-release*.82);
        if(!draft) {
            soft.color(rgba(c,power*.13));
            soft.lineWidth=10*S;
            soft.stroke(path);
        }
        g.color(rgba(c,power));
        g.lineWidth=(1.25+2.55*curl)*S;
        g.stroke(path);
        const head=(t*.56+.053*j)%1;
        g.color(rgba(ice,power));
        g.lineWidth=3*S;
        g.stroke(path.trim(Math.max(0,head-.047),head));
        if(!draft || (curl>.25 && release<.35)) {
            const [hx,hy]=path.pointAt(head);
            light(soft,hx,hy,15*S,c,power*.65);
        }
    }
}

/** Geometric PLAN B lettering in a ten-unit cap height. */
function signature(g,t) {
    const letters=[
        [[0,10,0,0,6,0,8,2,8,4,6,6,0,6]],
        [[0,0,0,10,8,10]],
        [[0,10,0,3,3,0,5,0,8,3,8,10],[0,6,8,6]],
        [[0,10,0,0,8,10,8,0]],
        [[0,10,0,0,6,0,8,2,8,3,6,5,0,5],[6,5,8,7,8,8,6,10,-.5,10]]
    ];
    letters.forEach((paths,i)=>{
        const p=ease(t,4.25+.09*i,4.95+.09*i)*(1-ease(t,6,6.65));
        if(!p) return;
        for(const path of paths) {
            const points=path.map((v,k)=> k%2 ? H/2+S*(214+v*5+20*(1-p)) :
                W/2+S*(v*5+(i*14+(i===4?5:0)-34.5)*(7-2*p)));
            stroke(g,points,i===4?gold:ice,p,5*S);
        }
    });
}

/** Draw a seven-segment FPS readout without loading a font or another layer. */
function meter(g,rate) {
    const masks=[63,6,91,79,102,109,125,7,127,111];
    const segments=[[0,0,4,1],[3,0,1,4],[3,4,1,4],[0,7,4,1],[0,4,1,4],[0,0,1,4],[0,3,4,1]];
    const digits=rate===null ? [64,64] : String(rate).split("").map(d=>masks[d]);
    const glyphs=digits.concat([0,113,115,109]);
    const unit=Math.max(1,Math.round(4*S*scale));
    g.color(rgba(night,.94));
    g.fillRect(0,0,(glyphs.length*6+2)*unit,12*unit);
    g.color(rgba(cyan,1));
    glyphs.forEach((mask,i)=>segments.forEach(([x,y,w,h],bit)=>{
        if(mask & (1<<bit)) g.fillRect((2+6*i+x)*unit,(2+y)*unit,w*unit,h*unit);
    }));
}

let rate=null;
/** Open the two physical pixel bands and extinguish their construction lines. */
function frame(t) {
    const top=Math.round(27*ease(t,6.5,9)), bottom=Math.round(37*ease(t,6.75,9.25));
    const box={x:0,y:top,width:W,height:H-top-bottom,opacity:1};
    desktop.place(box,"stretch");
    const analysis=ease(t,0,2)*(1-ease(t,7.25,9.5));
    if(live && t>=9.5) edges.stop();
    else edges.place({...box,opacity:analysis},"stretch");
    // The desktop placement alone defines the exact physical bounds at rest.
    // Keep fine strokes at native size and draw diffuse light at one third scale.
    function drawArt(background) {
        art.draw(g=>{
            const soft=background || g;
            g.clear(0);
            if(draft) { g.save(); g.scale(aw/W,ah/H); }
            if(!draft) {
                g.color(rgba(night,1));
                g.fillRect(0,0,W,top);
                g.fillRect(0,H-bottom,W,bottom);
            }
            soft.color(rgba(night,.68*analysis+.32*ease(t,1.8,3.75)*(1-ease(t,6.5,8.75))));
            soft.fillRect(0,0,W,H);
            scan(g,t,soft);
            if(t<9) traces(g,t,soft);
            signature(g,t);
            for(const y of [27,H-37]) {
                const span=W*.5*ease(t,6.75,8.25), a=1-ease(t,8.4,9.5);
                if(!span || !a) continue;
                stroke(g,[W/2-span,y,W/2+span,y],cyan,a,2*S);
                for(const sign of [-1,1]) light(g,W/2+sign*span,y,65*S,cyan,a);
            }
            if(draft) g.restore();
            if(showFps) meter(g,rate);
        });
    }
    if(glow) {
        glow.draw(soft=>{
            soft.clear(0);
            soft.scale(glow.w/W,glow.h/H);
            drawArt(soft);
        });
    } else drawArt(null);
}

/** Measure completed frames only when the optional readout is visible. */
let sample=Date.now(), count=0;
function drawAt(t) {
    if(showFps) {
        const now=Date.now();
        if(now-sample>=500) {
            rate=Math.round(1000*count/(now-sample));
            sample=now;
            count=0;
        }
        count++;
    }
    frame(t);
}

if(live) {
    // Keep the handoff on wall time even when a presentation misses its deadline.
    const start=Date.now();
    for(let t=0;t<10;t=(Date.now()-start)/1000) {
        drawAt(t);
        run(0);
    }
} else {
    on_show_frame(()=>drawAt(show_time().seconds));
}
