(() => {
  "use strict";
  // A local, read-only wallpaper. No external URL, network dependency, or
  // desktop hooks. The native exporter owns all four static art assets.
  const canvas = document.getElementById("city");
  const status = document.getElementById("status");
  const ctx = canvas.getContext("2d", { alpha: false, desynchronized: true });
  const MAX_FPS = 30;
  const settings = { fps: 24, useRealTime: true, hour: 18.5, paused: false };
  let pausedByHost = false;
  let loaded = null, movers = null;
  let frameId = 0, lastFrame = 0, viewW = 0, viewH = 0, dpr = 1;
  let targetScale = 1, offsetX = 0, offsetY = 0;
  let artBucket = -1, mixedGround = null, mixedObjects = null;
  let groundScratch = null, objectScratch = null;
  let currentHour = 18.5;
  let initialReady = false;
  let errorState = false;
  const point = (x, y) => ({x, y});
  const finite = value => Number.isFinite(value);
  const clamp = (x, lo, hi) => Math.max(lo, Math.min(hi, x));
  const normHour = hour => ((hour % 24) + 24) % 24;
  const smooth = x => { x = clamp(x, 0, 1); return x * x * (3 - 2 * x); };
  const DAY = [0x92acb2,0xb8c9bc,0xdacdb2];
  const NIGHT = [0x101c32,0x25354b,0x354151];
  const WARM = [0x566785,0xa48083,0xc7a480];

  function readProp(props, names) {
    for (const name of names) {
      if (Object.prototype.hasOwnProperty.call(props, name)) {
        const p = props[name];
        return p && typeof p === "object" && "value" in p ? p.value : p;
      }
    }
    return undefined;
  }
  function applyFps(value) {
    const n = Number(value);
    if (finite(n) && n > 0) settings.fps = clamp(Math.round(n), 1, MAX_FPS);
  }
  function applyProperties(properties) {
    if (!properties || typeof properties !== "object") return;
    applyFps(readProp(properties, ["fps", "targetfps"]));
    const realTime = readProp(properties, ["userealtime", "useRealTime", "realtime"]);
    if (typeof realTime === "boolean") settings.useRealTime = realTime;
    const h = readProp(properties, ["hour", "timehour"]);
    if (h !== undefined && finite(Number(h))) settings.hour = normHour(Number(h));
    const p = readProp(properties, ["paused", "pause"]);
    if (typeof p === "boolean") settings.paused = p;
    refresh();
  }
  // Wallpaper Engine's General and User callbacks are optional; regular
  // local Chromium loading also works without Wallpaper Engine.
  window.wallpaperPropertyListener = {
    applyUserProperties: applyProperties,
    applyGeneralProperties(properties) {
      if (properties && typeof properties === "object") applyFps(readProp(properties, ["fps"]));
      refresh();
    },
    setPaused(value) {
      pausedByHost = Boolean(value);
      refresh();
    }
  };

  function showError(reason) {
    errorState = true;
    stop();
    status.hidden = false;
    status.textContent = "Desktop City: не удалось загрузить город.\n" + reason +
      "\nПроверьте, что index.html, city.js, world.json и все четыре PNG находятся в одной папке.";
  }
  function color(rgb) { return [(rgb >>> 16) & 255, (rgb >>> 8) & 255, rgb & 255]; }
  function mix(a, b, amount) {
    return a.map((v, i) => v + (b[i] - v) * amount);
  }
  function rgb(col, alpha) {
    const ints = col.map(v => Math.round(clamp(v, 0, 255)));
    return alpha === undefined ? "rgb(" + ints.join(",") + ")" :
      "rgba(" + ints.join(",") + "," + clamp(alpha,0,1).toFixed(3) + ")";
  }
  function lit(col, day) {
    return mix([col[0] * .57, col[1] * .68, col[2] * .79], col, day);
  }
  function dim(col, f) { return col.map(v => v * f); }
  function daylight(hour) {
    const h = normHour(hour);
    return smooth((h - 5.4) / 3.2) * (1 - smooth((h - 16.8) / 3.6));
  }
  function twilight(hour) {
    return 1 - smooth(Math.min(Math.abs(hour - 6.7), Math.abs(hour - 18.5)) / 2.5);
  }
  function getHour() {
    if (!settings.useRealTime) return settings.hour;
    const now = new Date();
    return now.getHours() + now.getMinutes() / 60 + now.getSeconds() / 3600;
  }

  function drawBackdrop(hour) {
    const d = daylight(hour), t = twilight(hour);
    const gradient = ctx.createLinearGradient(0,0,viewW*.35,viewH);
    [0,.54,1].forEach((stop,i) => {
      const col = mix(mix(color(NIGHT[i]), color(DAY[i]), d), color(WARM[i]),
        t * [.30,.37,.43][i]);
      gradient.addColorStop(stop, rgb(col));
    });
    ctx.fillStyle = gradient;
    ctx.fillRect(0,0,viewW,viewH);
    // Edge darkness is intentionally subtle; most of the view is untouched.
    const r = Math.max(viewW,viewH);
    const vignette = ctx.createRadialGradient(viewW*.5,viewH*.47,r*.275,
      viewW*.5,viewH*.47,r*.73);
    vignette.addColorStop(0,"rgba(13,21,39,0)");
    vignette.addColorStop(1,"rgba(13,21,39," + (.12 + (1-d)*.09).toFixed(3) + ")");
    ctx.fillStyle = vignette;
    ctx.fillRect(0,0,viewW,viewH);
  }
  function sizeCanvas() {
    const w = Math.max(1, Math.round(window.innerWidth || canvas.clientWidth || 1));
    const h = Math.max(1, Math.round(window.innerHeight || canvas.clientHeight || 1));
    const density = Math.min(window.devicePixelRatio || 1, 1.5, Math.sqrt(7_500_000 / (w*h)));
    const realW = Math.max(1,Math.round(w*density));
    const realH = Math.max(1,Math.round(h*density));
    if (realW !== canvas.width || realH !== canvas.height) {
      canvas.width = realW; canvas.height = realH;
    }
    viewW=w; viewH=h; dpr=realW/w;
    if (loaded) {
      // Preserve the entire city on ultrawide and narrow monitors, with a
      // comfortable margin. No pointer-following or icon interaction.
      targetScale = Math.min((w*.975)/loaded.world.imageWidth, (h*.98)/loaded.world.imageHeight);
      offsetX=(w-loaded.world.imageWidth*targetScale)/2;
      offsetY=(h-loaded.world.imageHeight*targetScale)/2;
    }
  }
  window.addEventListener("resize", () => { sizeCanvas(); if(initialReady && !errorState) draw(); }, {passive:true});
  document.addEventListener("visibilitychange", refresh);
  window.addEventListener("pagehide", stop);

  function image(name) {
    return new Promise((resolve,reject) => {
      const img = new Image();
      img.onload = () => resolve(img);
      img.onerror = () => reject(new Error("Не найден или повреждён " + name));
      img.src = name;
    });
  }
  function xhrJson() {
    return new Promise((resolve,reject) => {
      let request;
      try {
        request = new XMLHttpRequest();
        request.open("GET", "world.json", true);
        request.onload = () => {
          try {
            if ((request.status < 200 || request.status >= 300) && request.status !== 0)
              throw new Error("HTTP " + request.status);
            resolve(JSON.parse(request.responseText));
          } catch (e) { reject(e); }
        };
        request.onerror = () => reject(new Error("Локальный world.json недоступен"));
        request.ontimeout = () => reject(new Error("Истекло время чтения world.json"));
        request.timeout = 6000;
        request.send();
      } catch(e) { reject(e); }
    });
  }
  async function getWorld() {
    if (window.DESKTOP_CITY_WORLD && typeof window.DESKTOP_CITY_WORLD === "object")
      return window.DESKTOP_CITY_WORLD;
    // In a permissive local CEF host, fetch or status-zero file XHR is
    // sufficient. When a normal browser blocks local JSON, try the optional
    // self-contained script copy generated alongside world.json.
    try {
      if (typeof fetch === "function") {
        const response = await fetch("world.json", {cache:"no-store"});
        if (response.ok || response.status === 0) return await response.json();
      }
    } catch (_) {}
    try { return await xhrJson(); } catch (_) {}
    return new Promise((resolve,reject) => {
      const script = document.createElement("script");
      script.src = "world-data.js";
      script.onload = () => window.DESKTOP_CITY_WORLD
        ? resolve(window.DESKTOP_CITY_WORLD)
        : reject(new Error("world-data.js не содержит карту города"));
      script.onerror = () => reject(new Error("world.json заблокирован локальным браузером и world-data.js отсутствует. Откройте через Wallpaper Engine."));
      document.head.appendChild(script);
    });
  }

  function validateWorld(world) {
    const keys = ["width","height","imageWidth","imageHeight","originX","originY",
      "cellWidth","cellHeight","anchorX","anchorY","seed"];
    if (!world || !keys.every(k => Number.isFinite(world[k])))
      throw new Error("Некорректный контракт world.json");
    if (world.width !== 18 || world.height !== 18 || world.imageWidth !== 1280 ||
        world.imageHeight !== 740 || world.originX !== 640 || world.originY !== 90 ||
        world.cellWidth !== 128 || world.cellHeight !== 192 ||
        world.anchorX !== 64 || world.anchorY !== 148)
      throw new Error("Размер карты или атласа не соответствует Desktop City V0.1");
    const kinds = new Set(["Road","Grass","Water","Home","Shop","Office","Park","Plaza"]);
    if (!Array.isArray(world.tiles) || world.tiles.length !== world.width * world.height ||
      world.tiles.some(t => !t || !kinds.has(t.kind) || !Number.isInteger(t.level) ||
        t.level < 1 || t.level > 4 || !Number.isInteger(t.variant) || t.variant < 0 || t.variant > 7))
      throw new Error("Некорректные клетки карты");
    return world;
  }
  function validateImage(img,w,h,name) {
    if (img.naturalWidth!==w || img.naturalHeight!==h)
      throw new Error("Несовместимый размер " + name + " (" + img.naturalWidth + "×" + img.naturalHeight + ")");
  }
  async function init() {
    if (!ctx) { showError("Этот браузер не поддерживает Canvas 2D."); return; }
    sizeCanvas(); currentHour=getHour();
    ctx.setTransform(dpr,0,0,dpr,0,0);drawBackdrop(currentHour);
    try {
      const [world0, gd, gn, od, on] = await Promise.all([getWorld(),
        image("ground-day.png"), image("ground-night.png"),
        image("objects-day.png"), image("objects-night.png")]);
      const world=validateWorld(world0);
      validateImage(gd,world.imageWidth,world.imageHeight,"ground-day.png");
      validateImage(gn,world.imageWidth,world.imageHeight,"ground-night.png");
      validateImage(od,world.cellWidth*world.width,world.cellHeight*world.height,"objects-day.png");
      validateImage(on,world.cellWidth*world.width,world.cellHeight*world.height,"objects-night.png");
      // Stable painter ordering of the static tiles.
      const order=Array.from({length:world.tiles.length},(_,i)=>i);
      order.sort((a,b)=>{const ax=a%world.width, ay=Math.floor(a/world.width);
        const bx=b%world.width, by=Math.floor(b/world.width);return (ax+ay)-(bx+by) || ax-bx;});
      loaded={world,gd,gn,od,on,order,
        buckets:Array.from({length:world.tiles.length},()=>[])};
      movers=new CityMotion(world);
      sizeCanvas();
      initialReady=true; status.hidden=true; refresh();
    } catch(e) { showError(e && e.message ? e.message : String(e)); }
  }
  // Cross-fade transparent imagery correctly in premultiplied-alpha space.
  // Cache a single blended atlas and ground image between daylight updates;
  // no massive pixel readback or per-tile compositing each frame.
  function blended(a,b,t,canvas0) {
    if(t<=0) return a;
    if(t>=1) return b;
    const g=canvas0.getContext("2d",{alpha:true});
    g.globalCompositeOperation="source-over";g.globalAlpha=1;
    g.clearRect(0,0,canvas0.width,canvas0.height);
    g.globalAlpha=1-t;g.drawImage(a,0,0);
    g.globalCompositeOperation="lighter";g.globalAlpha=t;g.drawImage(b,0,0);
    g.globalCompositeOperation="source-over";g.globalAlpha=1;
    return canvas0;
  }
  function scratch(w,h) { const c=document.createElement("canvas");c.width=w;c.height=h;return c; }
  function mixArt(hour) {
    const bucket=Math.round((1-daylight(hour))*96);
    if(bucket===artBucket) return;
    artBucket=bucket;
    const d=bucket/96;
    if(d>0 && d<1 && !groundScratch) {
      const w=loaded.world;
      groundScratch=scratch(w.imageWidth,w.imageHeight);
      objectScratch=scratch(w.width*w.cellWidth,w.height*w.cellHeight);
    }
    mixedGround=blended(loaded.gd,loaded.gn,d,groundScratch);
    mixedObjects=blended(loaded.od,loaded.on,d,objectScratch);
  }
  function project(x,y,e=0) {
    const w=loaded.world;
    return point(w.originX+(x-y)*32,w.originY+(x+y)*16-e);
  }
  function draw() {
    if(!initialReady || errorState) return;
    currentHour=getHour();
    mixArt(currentHour);
    ctx.setTransform(dpr,0,0,dpr,0,0);
    drawBackdrop(currentHour);
    ctx.setTransform(dpr*targetScale,0,0,dpr*targetScale,dpr*offsetX,dpr*offsetY);
    ctx.imageSmoothingEnabled=true;ctx.imageSmoothingQuality="high";
    const w=loaded.world;
    ctx.drawImage(mixedGround,0,0);
    for(const list of loaded.buckets) list.length=0;
    for(const a of movers.visible) {
      const x=Math.floor(a.x),y=Math.floor(a.y);
      if(x>=0 && x<w.width && y>=0 && y<w.height)
        loaded.buckets[y*w.width+x].push(a);
    }
    const d=daylight(currentHour);
    for(const i of loaded.order) {
      const x=i%w.width,y=Math.floor(i/w.width),p=project(x,y);
      const list=loaded.buckets[i];
      list.sort((a,b)=>(a.x+a.y)-(b.x+b.y) || a.id-b.id);
      // A person toward the back edge of an occupied park tile can slip
      // behind its foliage; all road actors remain above the road artwork.
      const park=w.tiles[i].kind==="Park";
      if(park) for(const a of list) if(a.x+a.y < x+y+.78) drawAgent(a,d);
      ctx.drawImage(mixedObjects,x*w.cellWidth,y*w.cellHeight,w.cellWidth,w.cellHeight,
        p.x-w.anchorX,p.y-w.anchorY,w.cellWidth,w.cellHeight);
      for(const a of list) if(!park || a.x+a.y >= x+y+.78) drawAgent(a,d);
    }
  }
  function stop() { if(frameId) cancelAnimationFrame(frameId); frameId=0;lastFrame=0; }
  function shouldRun() { return initialReady && !errorState && !document.hidden && !pausedByHost && !settings.paused; }
  function refresh() {
    stop();
    if(initialReady && !errorState && !document.hidden) draw();
    if(shouldRun()) frameId=requestAnimationFrame(tick);
  }
  function tick(now) {
    frameId=0;
    if(!shouldRun()) {lastFrame=0;return;}
    if(!lastFrame) lastFrame=now;
    const interval=1000/settings.fps;
    const elapsed=now-lastFrame;
    if(elapsed+0.25>=interval) {
      // Limiting delta independently of fps prevents catch-up jumps after a
      // long desktop pause or system resume.
      movers.step(Math.min(.15,Math.max(0,elapsed/1000)));
      lastFrame=now;draw();
    }
    if(shouldRun()) frameId=requestAnimationFrame(tick);
  }

  // Local seeded graph simulation. Each route is a continuous series of
  // neighbor edges. No respawning/teleporting along the visible path.
  const DX=[1,0,-1,0], DY=[0,1,0,-1];
  class CityMotion {
    constructor(world) {
      this.world=world; this.visible=[];
      let s=(Math.trunc(world.seed)^0x4d61726b)>>>0;
      if(!s)s=0x9e3779b9;
      this.random=()=>{s^=s<<13;s^=s>>>17;s^=s<<5;return(s>>>0)/4294967296;};
      const isPublic=kind=>kind==="Road"||kind==="Park"||kind==="Plaza";
      this.roads=this.graph((x,y)=>world.tiles[y*world.width+x].kind==="Road");
      this.paths=this.graph((x,y)=>{
        const kind=world.tiles[y*world.width+x].kind;
        if(isPublic(kind))return true;
        if(kind!=="Grass")return false;
        return DX.some((dx,d)=>{
          const a=x+dx,b=y+DY[d];
          return a>=0&&a<world.width&&b>=0&&b<world.height&&isPublic(world.tiles[b*world.width+a].kind);
        });
      });
      const people=world.tiles.reduce((n,t)=>n+(t.kind==="Home"?7+t.level*5:0),0);
      const carCount=this.roads.nodes.length?clamp(Math.floor(this.roads.nodes.length/4),4,24):0;
      const personCount=this.paths.nodes.length?Math.min(38,Math.max(8,
        Math.min(Math.floor(this.paths.nodes.length/3),Math.floor(people/14)+12))):0;
      this.cars=[]; this.people=[];
      for(let i=0;i<carCount;i++) {
        let car;
        for(let tries=0;tries<24;tries++) {
          car=this.spawn(this.roads,true,i);
          if(!this.cars.some(a=>a.from===car.from&&a.to===car.to&&Math.abs(a.t-car.t)<.4))break;
        }
        this.cars.push(car);
      }
      for(let i=0;i<personCount;i++)this.people.push(this.spawn(this.paths,false,carCount+i));
      this.all=this.cars.concat(this.people);
      this.updateVisible();
    }
    graph(allowed) {
      const w=this.world,n=w.width*w.height;
      const flags=new Uint8Array(n),edges=new Int32Array(n*4),nodes=[];
      edges.fill(-1);
      for(let y=0;y<w.height;y++)for(let x=0;x<w.width;x++)
        flags[y*w.width+x]=allowed(x,y)?1:0;
      for(let i=0;i<n;i++) {
        if(!flags[i])continue;
        const x=i%w.width,y=Math.floor(i/w.width);
        for(let d=0;d<4;d++){
          const a=x+DX[d],b=y+DY[d],j=b*w.width+a;
          if(a>=0&&a<w.width&&b>=0&&b<w.height&&flags[j])edges[i*4+d]=j;
        }
        if(edges[i*4]>=0||edges[i*4+1]>=0||edges[i*4+2]>=0||edges[i*4+3]>=0)nodes.push(i);
      }
      return{edges,nodes};
    }
    choose(graph,node,prior){
      const picks=[];
      for(let d=0;d<4;d++)if(graph.edges[node*4+d]>=0&&(prior<0||d!==((prior+2)&3)))picks.push(d);
      if(!picks.length)for(let d=0;d<4;d++)if(graph.edges[node*4+d]>=0)picks.push(d);
      if(prior>=0&&picks.includes(prior)&&this.random()<.57)return prior;
      return picks[Math.floor(this.random()*picks.length)];
    }
    spawn(graph,car,id){
      const from=graph.nodes[Math.floor(this.random()*graph.nodes.length)];
      const dir=this.choose(graph,from,-1),to=graph.edges[from*4+dir];
      const out={id,car,from,to,dir,previous:dir,t:.08+this.random()*.84,
        lane:car ? .165 : (.29+this.random()*.055)*(this.random()<.55?1:-1),
        pace:car ? .76+this.random()*.48 : .21+this.random()*.17,
        color:Math.floor(this.random()*8),x:0,y:0,heading:0,phase:this.random()*6.28};
      return out;
    }
    free(a) {
      let free=1-a.t;
      for(const b of this.cars) {
        if(a===b)continue;
        if(a.from===b.from&&a.to===b.to&&b.t>=a.t)
          free=Math.min(free,Math.max(0,b.t-a.t-.36));
      }
      return free;
    }
    canEnter(a,dir) {
      const next=this.roads.edges[a.to*4+dir];
      for(const b of this.cars) {
        if(a===b)continue;
        if(b.from===a.to&&b.to===next&&b.t<.36)return false;
      }
      return true;
    }
    move(a,dt){
      const graph=a.car?this.roads:this.paths;
      let budget=a.pace*dt;
      for(let h=0;h<4&&budget>1e-8;h++){
        let step=Math.min(budget,1-a.t);
        if(a.car)step=Math.min(step,this.free(a));
        a.t=clamp(a.t+step,0,1); budget-=step;
        if(a.t<.999999)break;
        const dir=this.choose(graph,a.to,a.dir);
        if(dir===undefined||(a.car&&!this.canEnter(a,dir)))break;
        a.from=a.to; a.to=graph.edges[a.from*4+dir];a.previous=a.dir;a.dir=dir;a.t=0;
      }
    }
    updateVisible(){
      const w=this.world.width;
      for(const a of this.all){
        const x0=a.from%w+.5,y0=Math.floor(a.from/w)+.5;
        const blend=smooth(a.t/.26);
        const prev=a.previous;
        const sideX=(-DY[prev]*(1-blend)-DY[a.dir]*blend)*a.lane;
        const sideY=(DX[prev]*(1-blend)+DX[a.dir]*blend)*a.lane;
        a.x=x0+DX[a.dir]*a.t+sideX;
        a.y=y0+DY[a.dir]*a.t+sideY;
        const h0=Math.atan2(DY[prev],DX[prev]),h1=Math.atan2(DY[a.dir],DX[a.dir]);
        const delta=Math.atan2(Math.sin(h1-h0),Math.cos(h1-h0));
        a.heading=h0+delta*blend;
      }
      this.visible=this.all;
    }
    step(dt) {
      if(!finite(dt)||dt<=0)return;
      const slices=Math.max(1,Math.ceil(dt/.05)),part=dt/slices;
      for(let s=0;s<slices;s++)for(const a of this.all){
        const before=a.t,old=a.from;
        this.move(a,part);
        if(!a.car && (a.from!==old||a.t!==before))a.phase+=part*a.pace*35;
      }
      this.updateVisible();
    }
  }

  const CAR=[0xb95245,0x527b99,0xddb869,0x809375,0xddd4c3,0x744c76,0x3e5b61,0x7e8188].map(color);
  const COAT=[0xd08b62,0x5d829e,0xe4c38c,0x7a9879,0xa36770,0xaaa1c2,0x587571,0xb57b52].map(color);
  const SKIN=[0xe8c29a,0xb98562,0xd4a17a,0x9d694d].map(color);
  function ellipse(p,rx,ry,fill) {
    ctx.beginPath();ctx.ellipse(p.x,p.y,rx,ry,0,0,Math.PI*2);
    ctx.fillStyle=fill;ctx.fill();
  }
  function poly(points,fill,stroke,width=.45) {
    ctx.beginPath();ctx.moveTo(points[0].x,points[0].y);
    for(let i=1;i<points.length;i++)ctx.lineTo(points[i].x,points[i].y);
    ctx.closePath();ctx.fillStyle=fill;ctx.fill();
    if(stroke){ctx.strokeStyle=stroke;ctx.lineWidth=width;ctx.lineJoin="round";ctx.stroke();}
  }
  function line(a,b,fill,width){
    ctx.beginPath();ctx.moveTo(a.x,a.y);ctx.lineTo(b.x,b.y);
    ctx.strokeStyle=fill;ctx.lineWidth=width;ctx.lineCap="round";ctx.stroke();
  }
  function drawAgent(a,d) {if(a.car)drawCar(a,d);else drawPerson(a,d);}
  const OUTLINE=[[-.208,-.074],[-.174,-.108],[.173,-.108],[.218,-.073],
    [.218,.073],[.173,.108],[-.174,.108],[-.208,.074]];
  const CABIN=[[-.124,-.083],[.116,-.083],[.116,.083],[-.124,.083]];
  const ROOF=[[-.072,-.061],[.048,-.061],[.048,.061],[-.072,.061]];
  const NORMALS=[[0,-1],[1,0],[0,1],[-1,0]];
  function drawCar(a,d){
    const c=Math.cos(a.heading),s=Math.sin(a.heading),night=1-d;
    const P=(f,g,h=0)=>project(a.x+c*f-s*g,a.y+s*f+c*g,h);
    const paint=lit(CAR[a.color],d),edge=rgb(dim(paint,.62));
    if(night>.18){
      const beam=rgb([250,222,169],.09*night);
      poly([P(.19,-.075),P(.54,-.125),P(.54,-.02),P(.19,-.026)],beam);
      poly([P(.19,.026),P(.54,.02),P(.54,.125),P(.19,.075)],beam);
    }
    const p=P(0,0);
    ellipse(point(p.x+.8,p.y+1.5),8.6,3.2,rgb([19,28,37],.18+.10*night));
    for(const f of [-.139,.144])for(const g of [-.104,.104]){
      const q=P(f,g,1.05);ellipse(q,1.32,1.6,rgb(lit(color(0x202c33),d)));
      ellipse(point(q.x,q.y+.1),.54,.70,rgb(lit(color(0x9aa3a0),d)));
    }
    for(let i=0;i<OUTLINE.length;i++){
      const A=OUTLINE[i],B=OUTLINE[(i+1)%OUTLINE.length];
      const nx=c*(B[1]-A[1])+s*(B[0]-A[0]);
      const ny=s*(B[1]-A[1])-c*(B[0]-A[0]);
      if(nx+ny>0)poly([P(A[0],A[1],.8),P(B[0],B[1],.8),P(B[0],B[1],3.25),P(A[0],A[1],3.25)],
        rgb(dim(paint,nx>ny?.76:.61)));
    }
    poly(OUTLINE.map(([f,g])=>P(f,g,3.25)),rgb(mix(paint,[255,255,255],.12)),edge);
    const base=CABIN.map(([f,g])=>P(f,g,3.25)),roof=ROOF.map(([f,g])=>P(f,g,5.95));
    const glass=lit(mix(color(0x708c9a),color(0x35526a),night*.55),.67+d*.33);
    for(let i=0;i<4;i++){
      const n=NORMALS[i],nx=c*n[0]-s*n[1],ny=s*n[0]+c*n[1];
      if(nx+ny<=0)continue;
      const j=(i+1)%4;
      poly([base[i],base[j],roof[j],roof[i]],rgb(i===1?glass:dim(glass,.76)),edge,.52);
      if(i===0||i===2)
        line(point((base[i].x+base[j].x)/2,(base[i].y+base[j].y)/2),
          point((roof[i].x+roof[j].x)/2,(roof[i].y+roof[j].y)/2),edge,.55);
    }
    poly(roof,rgb(mix(paint,[255,255,255],.22)),edge);
    line(P(-.065,-.045,6),P(.041,-.045,6),rgb(mix(paint,[255,255,255],.52)),.56);
    for(const g of [-.068,.068]){
      const h=P(.207,g,3.30),t=P(-.199,g,3.27);
      if(night>.5)ellipse(h,1.85,1.35,rgb([255,215,144],.13*night));
      ellipse(h,.95,.66,rgb(night>.2?color(0xffe6b7):lit(color(0xe1e0cf),d)));
      ellipse(t,.82,.57,rgb(night>.2?color(0xf8725c):lit(color(0xb74744),d)));
    }
  }
  function drawPerson(a,d){
    const p=project(a.x,a.y),q=project(a.x+Math.cos(a.heading)*.06,a.y+Math.sin(a.heading)*.06);
    let vx=q.x-p.x,vy=q.y-p.y;const len=Math.hypot(vx,vy)||1;vx/=len;vy/=len;
    const sx=-vy,sy=vx,stride=.81*Math.sin(a.phase);
    const coat=lit(COAT[a.color],d),skin=lit(SKIN[a.color%4],d),dark=rgb(lit(color(0x293848),d));
    const shoulder=point(p.x+vx*.25,p.y-4.5),hip=point(p.x,p.y-2.35);
    const head=point(shoulder.x+vx*.17,shoulder.y-1.85);
    ellipse(point(p.x+.55,p.y+.35),2.15,1.05,rgb([20,27,38],.18+.10*(1-d)));
    line(point(hip.x+sx*.35,hip.y+sy*.35),point(p.x+sx*.55+vx*stride,p.y+sy*.55+vy*stride),dark,1.02);
    line(point(hip.x-sx*.35,hip.y-sy*.35),point(p.x-sx*.55-vx*stride,p.y-sy*.55-vy*stride),dark,1.02);
    line(point(shoulder.x+sx*1.12,shoulder.y+sy*1.12),
      point(hip.x+sx*1.27-vx*stride*.53,hip.y+sy*1.27-vy*stride*.53),rgb(dim(coat,.83)),.78);
    line(point(shoulder.x-sx*1.12,shoulder.y-sy*1.12),
      point(hip.x-sx*1.27+vx*stride*.53,hip.y-sy*1.27+vy*stride*.53),rgb(dim(coat,.83)),.78);
    line(shoulder,hip,rgb(coat),2.48);
    line(point(shoulder.x-.50,shoulder.y-.30),point(shoulder.x-.22,shoulder.y+.63),rgb(mix(coat,[255,255,255],.18)),.65);
    ellipse(head,1.16,1.30,rgb(skin));
    ellipse(point(head.x-.16,head.y-.59),1.15,.62,rgb(lit(color(0x503b38),d)));
  }

  init();
})();
