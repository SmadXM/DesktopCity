(() => {
  "use strict";
  // A local, read-only wallpaper. No external URL, network dependency, or
  // desktop hooks. The native exporter owns all four static art assets.
  const canvas = document.getElementById("city");
  const status = document.getElementById("status");
  const ctx = canvas.getContext("2d", { alpha: false, desynchronized: true });
  const MAX_FPS = 30;
  const settings = { fps: 24, useRealTime: true, hour: 18.5, paused: false, framing: null, wallpaperZoom: null, density: null };
  let pausedByHost = false;
  let loaded = null, movers = null;
  let frameId = 0, lastFrame = 0, viewW = 0, viewH = 0, dpr = 1;
  let targetScale = 1, offsetX = 0, offsetY = 0;
  let artBucket = -1, mixedGround = null, mixedObjects = null;
  let groundScratch = null, objectScratch = null;
  let currentHour = 18.5;
  let weatherClock = 0, weatherParticles = [];
  // Explicit local file preview only. Normal Wallpaper Engine runs without
  // a query string and continue following the actual system clock/properties.
  const previewHour = (() => {
    if (location.protocol !== "file:") return null;
    const value = new URLSearchParams(location.search).get("hour");
    if (value === null || value.trim() === "") return null;
    const hour = Number(value);
    return Number.isFinite(hour) && hour >= 0 && hour < 24 ? hour : null;
  })();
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
  const WEATHER_SKY = {
    rain: {day:[0x738a9a,0x899ca1,0x9da9aa],night:[0x101b2c,0x243447,0x384556],warm:[0x506178,0x76828d,0x9d8e8b]},
    snow: {day:[0x94a9bb,0xb7c9d1,0xdbe0df],night:[0x14203b,0x2a3b54,0x465568],warm:[0x687a9b,0xa592a3,0xc7b5b3]}
  };
  const normalizeWeather = value => value === "rain" || value === "snow" ? value : "clear";
  const wrap01 = value => value - Math.floor(value);
  const normalizeFraming = value => value === "left" || value === "right" ? value : "center";
  const normalizeZoom = value => typeof value === "number" && finite(value) ? clamp(value,.75,1.25) : 1;
  const normalizeDensity = value => typeof value === "number" && finite(value) ? clamp(Math.round(value),25,100) : 100;
  function visibleAtDensity(a, density) {
    if(density>=100)return true;
    // Stable actor ID hash means moving agents do not flicker or affect simulation.
    let n=Math.imul((a.id+1)^loaded.world.seed,0x9e3779b9);
    n^=n>>>16;n=Math.imul(n,0x7feb352d);n^=n>>>15;
    return (n>>>0)%100<density;
  }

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
    const framing = readProp(properties,["framing","wallpaperframing"]);
    if(framing === "center" || framing === "left" || framing === "right") settings.framing=framing;
    const zoom = readProp(properties,["wallpaperzoom","wallpaperZoom","zoom"]);
    if(zoom !== undefined && finite(Number(zoom)))settings.wallpaperZoom=normalizeZoom(Number(zoom));
    const density = readProp(properties,["density","motiondensity","motionDensity"]);
    if(density !== undefined && finite(Number(density)))settings.density=normalizeDensity(Number(density));
    sizeCanvas();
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
    if (previewHour !== null) return previewHour;
    if (!settings.useRealTime) return settings.hour;
    const now = new Date();
    return now.getHours() + now.getMinutes() / 60 + now.getSeconds() / 3600;
  }

  function drawBackdrop(hour) {
    const d = daylight(hour), t = twilight(hour);
    // Native exports provide the weather-wet/snow-covered static surfaces.
    // The local sky color complements them; old packs keep the original palette.
    const palette = loaded && WEATHER_SKY[loaded.world.weather];
    const night = palette ? palette.night : NIGHT;
    const day = palette ? palette.day : DAY;
    const warm = palette ? palette.warm : WARM;
    const gradient = ctx.createLinearGradient(0,0,viewW*.35,viewH);
    [0,.54,1].forEach((stop,i) => {
      const col = mix(mix(color(night[i]), color(day[i]), d), color(warm[i]),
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
      const world=loaded.world;
      const framing=settings.framing ?? world.framing;
      const zoom=settings.wallpaperZoom ?? world.wallpaperZoom;
      const wide=framing==="center"?.975:.79;
      const tall=framing==="center"?.98:.95;
      targetScale=Math.min(w*wide/world.imageWidth,h*tall/world.imageHeight)*zoom;
      const spare=w-world.imageWidth*targetScale;
      const margin=Math.max(0,Math.min(w*.025,spare*.5));
      // Side framing reserves icon space on the opposite side. If the user
      // explicitly zooms beyond fit, center the overflow rather than hiding one edge.
      offsetX=spare<0||framing==="center"?spare*.5:framing==="left"?margin:spare-margin;
      offsetY=(h-world.imageHeight*targetScale)/2;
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
    return {...world,weather:normalizeWeather(world.weather),
      framing:normalizeFraming(world.framing),wallpaperZoom:normalizeZoom(world.wallpaperZoom),density:normalizeDensity(world.density)};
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
      movers=new CityMotion(world,currentHour);
      weatherClock=0;
      weatherParticles=makeWeatherParticles(world);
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
    const motionDensity=settings.density ?? w.density;
    for(const a of movers.visible) {
      if(!visibleAtDensity(a,motionDensity))continue;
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
    drawWeather(d);
  }

  // Fixed, seeded pools stay stable across resizes. Weather time advances
  // only with the bounded simulation delta, so host/user pause still works.
  // Particles are tiny separated paths; the real exported city remains visible.
  function makeWeatherParticles(world) {
    if(world.weather==="clear") return [];
    const rain=world.weather==="rain";
    let state=(Math.imul(Math.trunc(world.seed),0x9e3779b9)^(rain?0x5241494e:0x534e4f57))>>>0;
    if(!state) state=0x6d2b79f5;
    const random=()=>{state^=state<<13;state^=state>>>17;state^=state<<5;return(state>>>0)/4294967296;};
    return Array.from({length:rain?84:60},(_,i)=>({
      x:random(),y:random(),group:i%3,
      speed:rain?.28+random()*.24:.028+random()*.038,
      size:rain?9+random()*11:.65+random()*1.05,
      drift:rain?.04+random()*.045:.006+random()*.012,
      phase:random()*Math.PI*2,sway:.65+random()*.8
    }));
  }
  function drawWeather(day) {
    if(!weatherParticles.length || !loaded || loaded.world.weather==="clear")return;
    const rain=loaded.world.weather==="rain";
    const scale=clamp(Math.min(viewW,viewH)/740,.70,1.50);
    const tint=rain?mix([196,216,232],[104,132,147],day*.72):mix([218,231,247],[250,252,255],day);
    ctx.save();
    ctx.setTransform(dpr,0,0,dpr,0,0);
    ctx.lineCap="round";
    for(let group=0;group<3;group++) {
      ctx.beginPath();
      for(const p of weatherParticles) {
        if(p.group!==group)continue;
        let x=wrap01(p.x+weatherClock*p.drift+(rain?0:Math.sin(weatherClock*p.sway+p.phase)*.009))*viewW;
        let y=wrap01(p.y+weatherClock*p.speed)*viewH;
        const size=p.size*scale;
        if(rain){
          ctx.moveTo(x,y);ctx.lineTo(x-size*.23,y-size);
        }else{
          ctx.moveTo(x+size,y);ctx.arc(x,y,size,0,Math.PI*2);
        }
      }
      if(rain){
        ctx.lineWidth=(.56+group*.12)*scale;
        ctx.strokeStyle=rgb(tint,.16+group*.055+(1-day)*.055);
        ctx.stroke();
      }else{
        ctx.fillStyle=rgb(tint,.35+group*.10+(1-day)*.08);
        ctx.fill();
      }
    }
    ctx.restore();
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
      const dt=Math.min(.15,Math.max(0,elapsed/1000));
      movers.step(dt,getHour());
      if(weatherParticles.length)weatherClock+=dt;
      lastFrame=now;draw();
    }
    if(shouldRun()) frameId=requestAnimationFrame(tick);
  }

  // A fixed, seeded pool follows the actual exported road/walkway graph.
  // Time of day alters intentions; visible route positions are never respawned.
  const DX=[1,0,-1,0], DY=[0,1,0,-1];
  const RHYTHM_INTERVAL=.65, BOUNDARY_TRAVEL=.96, VEHICLE_GAP=.36;
  const heading=d=>Math.atan2(DY[d],DX[d]);
  const lerpAngle=(a,b,t)=>a+Math.atan2(Math.sin(b-a),Math.cos(b-a))*t;
  function dailyWindow(hour,dawn,rise,fall,dusk) {
    return smooth((hour-dawn)/(rise-dawn))*(1-smooth((hour-fall)/(dusk-fall)));
  }

  class CityMotion {
    constructor(world,hour) {
      this.world=world; this.visible=[]; this.hour=normHour(hour); this.rhythmTimer=0;
      this.carCursor=0; this.walkerCursor=0;
      let s=(Math.trunc(world.seed)^0x4d61726b)>>>0;
      if(!s)s=0x9e3779b9;
      this.random=()=>{s^=s<<13;s^=s>>>17;s^=s<<5;return(s>>>0)/4294967296;};
      this.updateActivity();
      const isPublic=kind=>kind==="Road"||kind==="Park"||kind==="Plaza";
      this.roads=this.graph((x,y)=>world.tiles[y*world.width+x].kind==="Road",false);
      this.paths=this.graph((x,y)=>{
        const kind=world.tiles[y*world.width+x].kind;
        if(isPublic(kind))return true;
        if(kind!=="Grass")return false;
        return DX.some((dx,d)=>{
          const a=x+dx,b=y+DY[d];
          return this.inBounds(a,b)&&isPublic(world.tiles[b*world.width+a].kind);
        });
      },true);
      const people=world.tiles.reduce((n,t)=>n+(t.kind==="Home"?7+t.level*5:0),0);
      const carCount=this.roads.nodes.length?clamp(Math.floor(this.roads.nodes.length/4),4,24):0;
      const personCount=this.paths.nodes.length?Math.min(38,Math.max(8,
        Math.min(Math.floor(this.paths.nodes.length/3),Math.floor(people/14)+12))):0;
      this.cars=[]; this.people=[];

      // A loaded city already has a plausible current-hour state. Seed the
      // initial parked subset into genuine straight curb slots (not arbitrary
      // road cells). Subsequent clock changes always park/merge visibly.
      const slots=[];
      for(const to of this.roads.nodes)for(let d=0;d<4;d++){
        if(this.parkSite(to,d))
          slots.push({to,dir:d,from:this.roads.edges[to*4+((d+2)&3)]});
      }
      this.parkingCapacity=slots.length;
      const initialParked=this.parkTarget(carCount);
      for(let i=0;i<carCount;i++) {
        let car;
        if(i<initialParked&&slots.length){
          const slot=slots.splice(Math.floor(this.random()*slots.length),1)[0];
          car=this.spawn(this.roads,true,i,slot);
        } else {
          for(let tries=0;tries<24;tries++) {
            car=this.spawn(this.roads,true,i);
            if(!this.cars.some(a=>a.parkingMix<.999&&a.from===car.from&&
                a.to===car.to&&Math.abs(a.t-car.t)<VEHICLE_GAP))break;
          }
        }
        this.cars.push(car);
      }
      for(let i=0;i<personCount;i++)this.people.push(this.spawn(this.paths,false,carCount+i));

      // Start the off-city part of the fixed pedestrian pool outside a
      // reachable walkable border, not hidden within apartments. This is
      // initial placement only; later disappearance requires real travel to
      // the border, and people return along that same exit path.
      const eligible=this.people.filter(a=>this.paths.exitDistance[a.to]>=0);
      let initialOutside=this.withdrawTarget(personCount,eligible.length);
      for(const a of eligible) {
        if(initialOutside<=0)break;
        if(this.seedOutside(a)) initialOutside--;
      }
      this.all=this.cars.concat(this.people);
      this.updateVisible();
    }

    inBounds(x,y) {return x>=0&&x<this.world.width&&y>=0&&y<this.world.height;}
    updateActivity() {
      const hour=this.hour;
      this.business=dailyWindow(hour,5.5,8.5,18,22);
      this.leisure=dailyWindow(hour,9.5,12,19.5,22.5);
      this.commute=Math.max(dailyWindow(hour,5.5,7.5,8.5,10),
        dailyWindow(hour,15,16.8,18,20.5));
    }
    parkTarget(count) {
      const circulation=.24+.37*this.business+.36*this.commute;
      return clamp(Math.round(count*(1-circulation)),0,
        Math.min(this.parkingCapacity,Math.max(0,count-2)));
    }
    withdrawTarget(count,eligible) {
      const fraction=clamp(.20+.52*this.business+.25*this.leisure+.08*this.commute,.20,1);
      return Math.min(eligible,clamp(Math.round(count*(1-fraction)),0,Math.max(0,count-4)));
    }
    adjustIntentions() {
      // Only one car and one pedestrian intention per interval. A sudden
      // manual hour change does not instantly remove the moving crowd.
      const targetPark=this.parkTarget(this.cars.length);
      const requested=this.cars.reduce((sum,a)=>sum+(a.parkRequested?1:0),0);
      if(requested!==targetPark){
        const park=requested<targetPark;
        for(let off=0;off<this.cars.length;off++){
          const i=(this.carCursor+off)%this.cars.length,a=this.cars[i];
          if(a.parkRequested===park)continue;
          a.parkRequested=park;this.carCursor=(i+1)%this.cars.length;break;
        }
      }
      const eligible=this.people.reduce((sum,a)=>sum+(this.paths.exitDistance[a.to]>=0?1:0),0);
      const targetWithdraw=this.withdrawTarget(this.people.length,eligible);
      const leaving=this.people.reduce((sum,a)=>sum+(a.withdrawRequested?1:0),0);
      if(leaving!==targetWithdraw){
        const withdraw=leaving<targetWithdraw;
        for(let off=0;off<this.people.length;off++){
          const i=(this.walkerCursor+off)%this.people.length,a=this.people[i];
          if(a.withdrawRequested===withdraw||(withdraw&&this.paths.exitDistance[a.to]<0))continue;
          a.withdrawRequested=withdraw;
          if(withdraw)a.dwell=0;
          this.walkerCursor=(i+1)%this.people.length;break;
        }
      }
    }

    graph(allowed,walking) {
      const w=this.world,n=w.width*w.height;
      const flags=new Uint8Array(n),edges=new Int32Array(n*4),nodes=[];
      const exits=new Int8Array(n),shop=new Uint8Array(n),park=new Uint8Array(n);
      edges.fill(-1);exits.fill(-1);
      for(let y=0;y<w.height;y++)for(let x=0;x<w.width;x++){
        const id=y*w.width+x,kind=w.tiles[id].kind;
        if(!allowed(x,y))continue;
        flags[id]=1;
        if(walking){
          park[id]=kind==="Park"||kind==="Plaza"?1:0;
          shop[id]=DX.some((dx,d)=>{
            const a=x+dx,b=y+DY[d];
            if(!this.inBounds(a,b))return false;
            const neighbor=w.tiles[b*w.width+a].kind;
            return neighbor==="Shop"||neighbor==="Office";
          })?1:0;
          // Only actual connected public map-border cells can be exits.
          exits[id]=x===0?2:y===0?3:x===w.width-1?0:y===w.height-1?1:-1;
        }
      }
      for(let i=0;i<n;i++) {
        if(!flags[i])continue;
        const x=i%w.width,y=Math.floor(i/w.width);
        let connected=false;
        for(let d=0;d<4;d++){
          const a=x+DX[d],b=y+DY[d],j=b*w.width+a;
          if(this.inBounds(a,b)&&flags[j]){edges[i*4+d]=j;connected=true;}
        }
        if(connected)nodes.push(i);else exits[i]=-1;
      }
      return {edges,nodes,exits,
        exitDistance:this.distances(edges,nodes,i=>exits[i]>=0),
        shopDistance:this.distances(edges,nodes,i=>shop[i]!==0),
        parkDistance:this.distances(edges,nodes,i=>park[i]!==0)};
    }
    distances(edges,nodes,isSource) {
      // Multi-source BFS once per loaded exported map, not on animation ticks.
      const dist=new Int16Array(edges.length/4);dist.fill(-1);
      const queue=[];
      for(const i of nodes)if(isSource(i)){dist[i]=0;queue.push(i);}
      for(let start=0;start<queue.length;start++){
        const i=queue[start];
        for(let d=0;d<4;d++){
          const neighbor=edges[i*4+d];
          if(neighbor>=0&&dist[neighbor]<0){dist[neighbor]=dist[i]+1;queue.push(neighbor);}
        }
      }
      return dist;
    }
    choose(graph,node,prior,a=null){
      const picks=[],weights=[];
      if(a&&!a.car&&a.withdrawRequested&&graph.exitDistance[node]>=0) {
        const distance=graph.exitDistance[node];
        for(let d=0;d<4;d++){
          const next=graph.edges[node*4+d];
          // A genuine shortest border route, allowed to turn around.
          if(next>=0&&graph.exitDistance[next]===distance-1)picks.push(d);
        }
        if(picks.length)return picks[Math.floor(this.random()*picks.length)];
      }
      const reversal=prior<0?-1:((prior+2)&3);
      let total=0;
      const shop=a&&!a.car?this.business*(1-.45*a.affinity):0;
      const park=a&&!a.car?this.leisure*(.45+.55*a.affinity):0;
      const attraction=(here,next,strength)=>next<0?0:next===0?Math.round(4*strength):
        here>next?Math.round(2.5*strength):0;
      for(let d=0;d<4;d++){
        const next=graph.edges[node*4+d];
        if(next<0||d===reversal)continue;
        let weight=d===prior?5:2;
        if(a&&!a.car){
          weight+=attraction(graph.shopDistance[node],graph.shopDistance[next],shop);
          weight+=attraction(graph.parkDistance[node],graph.parkDistance[next],park);
        }
        picks.push(d);weights.push(weight);total+=weight;
      }
      if(!picks.length)return reversal>=0&&graph.edges[node*4+reversal]>=0?reversal:undefined;
      let ticket=this.random()*total;
      for(let i=0;i<picks.length;i++){ticket-=weights[i];if(ticket<0)return picks[i];}
      return picks[picks.length-1];
    }
    spawn(graph,car,id,slot=null){
      const from=slot?slot.from:graph.nodes[Math.floor(this.random()*graph.nodes.length)];
      const dir=slot?slot.dir:this.choose(graph,from,-1),to=graph.edges[from*4+dir];
      const out={id,car,from,to,dir,previous:dir,t:slot?1:.08+this.random()*.84,
        lane:car ? .165 : (.29+this.random()*.055)*(this.random()<.55?1:-1),
        pace:car ? .76+this.random()*.48 : .21+this.random()*.17,
        color:Math.floor(this.random()*8),x:0,y:0,heading:0,phase:this.random()*6.28,
        affinity:this.random(),parkRequested:Boolean(slot),parkingMix:slot?1:0,
        withdrawRequested:false,dwell:0,dwellDone:false,
        boundaryState:0,boundaryDirection:-1,boundaryProgress:0};
      return out;
    }
    seedOutside(a){
      // Locate a real exit from the agent's connected component. This method
      // runs only before the first frame; a visible agent is never moved here.
      let to=a.to,distance=this.paths.exitDistance[to];
      if(distance<0)return false;
      while(distance>0){
        let next=-1;
        for(let d=0;d<4;d++){
          const n=this.paths.edges[to*4+d];
          if(n>=0&&this.paths.exitDistance[n]===distance-1){next=n;break;}
        }
        if(next<0)return false;
        to=next;distance--;
      }
      const exit=this.paths.exits[to];
      if(exit<0)return false;
      let from=-1,dir=-1;
      for(let d=0;d<4;d++){
        const neighbor=this.paths.edges[to*4+d];
        if(neighbor>=0){from=neighbor;dir=(d+2)&3;break;}
      }
      if(from<0||this.paths.edges[from*4+dir]!==to)return false;
      a.from=from;a.to=to;a.dir=dir;a.previous=dir;a.t=1;
      a.boundaryDirection=exit;a.boundaryState=2;a.boundaryProgress=1;
      a.withdrawRequested=true;
      return true;
    }

    parkSite(node,d) {
      const g=this.roads,e=g.edges,offset=node*4;
      if(e[offset+d]<0||e[offset+((d+2)&3)]<0||
        e[offset+((d+1)&3)]>=0||e[offset+((d+3)&3)]>=0)return false;
      const x=node%this.world.width-DY[d],y=Math.floor(node/this.world.width)+DX[d];
      return this.inBounds(x,y)&&this.world.tiles[y*this.world.width+x].kind!=="Water";
    }
    canPark(a) {
      if(!this.parkSite(a.to,a.dir))return false;
      return !this.cars.some(b=>a!==b&&b.to===a.to&&b.dir===a.dir&&b.parkingMix>0);
    }
    canMerge(a) {
      return !this.cars.some(b=>a!==b&&b.parkingMix<.999&&
        ((b.from===a.from&&b.to===a.to&&b.t>.36)||
         (b.from===a.to&&b.dir===a.dir&&b.t<.36)));
    }
    free(a) {
      let free=1-a.t;
      for(const b of this.cars) {
        if(a===b||b.parkingMix>=.999)continue;
        if(a.from===b.from&&a.to===b.to&&b.t>a.t)
          free=Math.min(free,Math.max(0,b.t-a.t-VEHICLE_GAP));
      }
      return free;
    }
    canEnter(a,dir) {
      const next=this.roads.edges[a.to*4+dir];
      for(const b of this.cars) {
        if(a===b||b.parkingMix>=.999)continue;
        if(b.from===a.to&&b.to===next&&b.t<VEHICLE_GAP)return false;
      }
      return true;
    }
    tryDwell(a,graph) {
      const park=graph.parkDistance[a.to]===0;
      const shop=graph.shopDistance[a.to]===0;
      if(!park&&!shop)return false;
      const attraction=(park?this.leisure*(.45+.55*a.affinity):0)+
        (shop?this.business*(1-.45*a.affinity):0);
      if(this.random()>=Math.min(.38,.06+attraction*.20))return false;
      // The stop is on a public park/plaza cell or accessible shop frontage,
      // not inside a building; no disappearance while loitering.
      a.dwell=(.7+2*this.random())*(1+attraction*.65);
      return true;
    }
    advanceBoundary(a,dt) {
      const delta=a.pace*dt/BOUNDARY_TRAVEL;
      if(a.withdrawRequested){
        a.boundaryState=1;
        a.boundaryProgress=Math.min(1,a.boundaryProgress+delta);
        if(a.boundaryProgress>=1)a.boundaryState=2;
      }else{
        a.boundaryState=3;
        a.boundaryProgress=Math.max(0,a.boundaryProgress-delta);
        if(a.boundaryProgress<=0){a.boundaryState=0;a.dwellDone=true;}
      }
    }

    move(a,dt){
      const graph=a.car?this.roads:this.paths;
      if(a.car&&a.parkingMix>0){
        // Slide sideward from the driving lane to the curb and later merge
        // back only when the adjacent lane segment has room.
        if(a.parkRequested)a.parkingMix=Math.min(1,a.parkingMix+dt*.75);
        else if(a.parkingMix<.999||this.canMerge(a))
          a.parkingMix=Math.max(0,a.parkingMix-dt*.75);
        return;
      }
      if(!a.car){
        if(a.boundaryState!==0){this.advanceBoundary(a,dt);return;}
        if(a.dwell>0){a.dwell=Math.max(0,a.dwell-dt);return;}
      }
      const paceFactor=a.car?(this.parkingCapacity===0 ? .60+.40*this.business : .88+.12*(1-this.commute)):
        .75+.25*this.business;
      let budget=a.pace*paceFactor*dt;
      for(let h=0;h<4&&budget>1e-8;h++){
        let step=Math.min(budget,1-a.t);
        if(a.car)step=Math.min(step,this.free(a));
        a.t=clamp(a.t+step,0,1); budget-=step;
        if(a.t<.999999)break;

        if(a.car&&a.parkRequested&&this.canPark(a)){
          a.parkingMix=Math.min(1,dt*.75);
          return;
        }
        if(!a.car){
          const exit=graph.exits[a.to];
          if(a.withdrawRequested&&exit>=0){
            a.boundaryState=1;a.boundaryDirection=exit;a.boundaryProgress=0;
            return;
          }
          if(!a.dwellDone){
            a.dwellDone=true;
            if(!a.withdrawRequested&&this.tryDwell(a,graph))return;
          }
        }
        const dir=this.choose(graph,a.to,a.dir,a);
        if(dir===undefined||(a.car&&!this.canEnter(a,dir)))return;
        a.from=a.to; a.to=graph.edges[a.from*4+dir];a.previous=a.dir;a.dir=dir;a.t=0;
        a.dwellDone=false;
      }
    }
    updateVisible(){
      const w=this.world.width,h=this.world.height;this.visible.length=0;
      for(const a of this.all){
        if(a.boundaryState===2)continue;
        if(a.boundaryState){
          const dir=a.boundaryDirection,prior=a.dir,p=a.boundaryProgress;
          a.x=a.to%w+.5-DY[prior]*a.lane+DX[dir]*BOUNDARY_TRAVEL*p;
          a.y=Math.floor(a.to/w)+.5+DX[prior]*a.lane+DY[dir]*BOUNDARY_TRAVEL*p;
          const inward=a.boundaryState===3?Math.PI:0;
          a.heading=lerpAngle(heading(prior),heading(dir)+inward,smooth(p/.35));
        }else{
          const x0=a.from%w+.5,y0=Math.floor(a.from/w)+.5;
          const blend=smooth(a.t/.28),prev=a.previous,park=smooth(a.parkingMix)*.22;
          const sideX=-DY[prev]*a.lane*(1-blend)-DY[a.dir]*(a.lane*blend+park);
          const sideY=DX[prev]*a.lane*(1-blend)+DX[a.dir]*(a.lane*blend+park);
          a.x=x0+DX[a.dir]*a.t+sideX;
          a.y=y0+DY[a.dir]*a.t+sideY;
          a.heading=lerpAngle(heading(prev),heading(a.dir),blend);
        }
        // The renderer crops to real map bounds. A withdrawn pedestrian
        // vanishes only after crossing the visible edge of their exit cell.
        if(a.x>=0&&a.x<w&&a.y>=0&&a.y<h)this.visible.push(a);
      }
    }
    step(dt,hour) {
      if(!finite(dt)||dt<=0)return;
      if(finite(hour))this.hour=normHour(hour);
      this.updateActivity();
      const slices=Math.max(1,Math.ceil(dt/.05)),part=dt/slices;
      for(let s=0;s<slices;s++){
        this.rhythmTimer+=part;
        if(this.rhythmTimer>=RHYTHM_INTERVAL){
          this.rhythmTimer-=RHYTHM_INTERVAL;this.adjustIntentions();
        }
        for(const a of this.all){
          const before=a.t,old=a.from,edge=a.boundaryProgress;
          this.move(a,part);
          if(!a.car&&(a.from!==old||a.t!==before||a.boundaryProgress!==edge))a.phase+=part*a.pace*35;
        }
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
    const powered=1-smooth(a.parkingMix);
    const P=(f,g,h=0)=>project(a.x+c*f-s*g,a.y+s*f+c*g,h);
    const paint=lit(CAR[a.color],d),edge=rgb(dim(paint,.62));
    if(night*powered>.18){
      const beam=rgb([250,222,169],.09*night*powered);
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
      if(night*powered>.5)ellipse(h,1.85,1.35,rgb([255,215,144],.13*night*powered));
      const glow=clamp((night-.16)/.5,0,1)*powered;
      ellipse(h,.95,.66,rgb(mix(lit(color(0xe1e0cf),d),color(0xffe6b7),glow)));
      ellipse(t,.82,.57,rgb(mix(lit(color(0xb74744),d),color(0xf8725c),glow)));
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
