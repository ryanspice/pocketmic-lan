/* PocketMic's ice field. All geometry and surface detail are generated here.
   A landscape pass runs once per size. The ice and its mirror share a depth
   buffer; the final pass refracts the mirror through the frozen surface. */
(() => {
'use strict';

const screen = `#version 300 es
out vec2 uv;
void main(){
  uv = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
  gl_Position = vec4(uv * 2.0 - 1.0, 0, 1);
}`;

const common = `#version 300 es
precision highp float;
uniform sampler2D grain;
uniform float horizon;
uniform float mobile;
uniform float aspect;
out vec4 frag;

float sat(float x){ return clamp(x, 0., 1.); }
float n(vec2 p){ return textureLod(grain, (p + .5) / 256., 0.).r; }
float cloud(vec2 p){
  mat2 turn = mat2(1.62,-1.25,1.25,1.62);
  return n(p)*.51 + n(turn*p)*.27 + n(turn*turn*p)*.14 + n(turn*turn*turn*p)*.08;
}
float bell(float v){ return exp(-v*v); }
float hash(vec2 p){
  vec3 v = fract(p.xyx * vec3(.1031,.11369,.13787));
  v += dot(v, v.yzx + 19.19);
  return fract((v.x+v.y)*v.z);
}
`;

const landscape = common + `
in vec2 uv;

float stars(vec2 p, float density){
  vec2 id = floor(p);
  vec3 m = textureLod(grain, (id + .5)/256., 0.).rgb;
  vec2 delta = fract(p)-mix(vec2(.12),vec2(.88),m.xy);
  float d = dot(delta,delta);
  return step(1.-density,m.z) * (.4+.6*hash(id)) * (exp(-d*1150.) + .085*exp(-d*44.));
}

vec3 polarSky(vec2 p){
  float u = p.x;
  float h = p.y - horizon;
  float focus = .57 + .43 * smoothstep(.32,.93,u);
  float sun = bell((u-.845)*3.7);
  vec3 night = vec3(.006,.012,.063);
  vec3 color = night + vec3(.024,.114,.36)*exp(-3.25*h);
  color += vec3(.02,.16,.43) * sun * exp(-2.4*h);
  color += mix(vec3(.12,.21,.55),vec3(.29,.63,.75),sun)*exp(-12.*h);
  color += vec3(.45,.29,.47)*exp(-38.*h) * (.52+sun);
  vec2 q = vec2(u*aspect,h);
  float dust = cloud(q*vec2(5.,9.) + 27.);
  float veil = cloud(q*vec2(9.,25.) + 3.*dust);
  color += vec3(.085,.11,.24)*max(0., dust+.6*veil-.62)*focus;
  float star = stars(q*32.,.13) + .68*stars(q*62.,.092) + .43*stars(q*98.,.064);
  color += vec3(.68,.88,1.)*star*smoothstep(.03,.19,h);

  // Three veils of polar light, with finer vertical rays above each fold.
  for(int i=0;i<3;i++){
    float layer = float(i);
    float x = u + h*.19 - .035*layer + .009*sin(11.*h + layer);
    float fold = sin(6.4*x - 2.4 + .4*layer) * .11 + .025*sin(17.*x+layer);
    float altitude = h - (.235+.082*layer+fold+.43*(x-.58)+.014*n(vec2(x*35.,layer+31.)));
    float rays = n(vec2(x*172.,34.+layer))*.4+n(vec2(x*68.,layer))*.6;
    float band = smoothstep(-.038,.018,altitude) * exp(-max(altitude,0.)*(8.+layer*4.));
    band *= (.5+rays) * bell((u-.78+.09*layer)*3.6);
    color += mix(vec3(.025,.49,.5),vec3(.26,.068,.48),layer*.45) * band * .59;
  }
  color += vec3(.13,.21,.32)*bell(h*11.)*sun;
  color += vec3(.13,.08,.21)*bell(h*15.)*bell((u-.54)*4.);
  return color;
}

// Crests of distant snow-covered ranges. Along each face, sloping coordinates
// align exposed rock and snow with the windward ridges.
vec3 ranges(vec2 p, vec3 sky){
  float h = p.y-horizon;
  for(int i=0;i<3;i++){
    float layer = float(i);
    float offset = layer*45. + 29.;
    float x = mix(p.x, .33+p.x*.49,mobile) * (1. + .24*layer);
    float mass = .012 + .045*bell((p.x-.98)*7.) + .025*bell((p.x-.54)*8.)
                  + .02*bell((p.x-.03)*6.);
    float z = cloud(vec2(x*18.,offset));
    float top = (mass*(z*1.25+.2) + .016*n(vec2(x*96.,offset))
      + .006*n(vec2(x*310.,offset)) + .0025*n(vec2(x*880.,offset))) * (1.-layer*.28);
    top *= mix(1.,.73,mobile);
    float depth = top - h;
    if(depth < 0.) continue;
    float face = cloud(vec2((x+depth*.29)*116.,offset+depth*38.));
    float snow = smoothstep(.37,.7,face + .38*(1.-depth/top) + .18*n(p*430.) - .48);
    float mist = bell(h*31.);
    vec3 rock = mix(vec3(.07,.16,.38),vec3(.013,.04,.14),layer*.46);
    vec3 ridge = mix(rock,vec3(.52,.74,1.), snow*.66) + vec3(.108,.155,.26)*mist;
    sky = mix(sky,ridge, .46+.19*layer);
  }
  return sky;
}

// The camera is .11 units above a horizontal ice sheet. Project the crack
// network onto that plane, so fissures recede to the real horizon.
vec2 cracks(vec2 p){
  vec2 cell = floor(p);
  vec2 f = fract(p);
  float near = 10., next = 10.;
  for(int i=-1;i<=1;i++) for(int j=-1;j<=1;j++){
    vec2 k = vec2(float(i),float(j));
    vec2 site = textureLod(grain,(cell+k+.5)/256.,0.).gb;
    vec2 v = k + .84*site + .08 - f;
    float d = dot(v,v);
    next = min(next,max(near,d));
    near = min(near,d);
  }
  return vec2(next-near, near);
}
vec3 lake(vec2 p){
  float h = horizon - p.y;
  float d = .11/max(.002,h);
  vec2 pos = vec2((p.x-.5)*aspect*d,d);
  float frost = cloud(pos*vec2(7.,24.));
  float scratch = n(pos * vec2(67.,315.));
  vec2 q = vec2(p.x, horizon+h + .012*(frost-.5) + .004*(scratch-.5));
  vec3 col = ranges(q, polarSky(q)) * vec3(.46,.64,.8);
  col += vec3(.022,.071,.11)*bell(h*6.);
  col += vec3(.008,.085,.17)*frost;
  col += vec3(.025,.15,.3)*smoothstep(.65,.92,frost)*scratch;
  float distortion = cloud(pos*13.);
  vec2 coarse = vec2(cloud(pos*3.),cloud(pos*3. + 160.));
  vec2 split = cracks(pos*vec2(4.1,6.) + coarse*.59 + vec2(.105,.083)*distortion + .024*frost);
  vec2 chip = cracks(pos*vec2(14.,22.)+.092*distortion + .13*frost + coarse*.5);
  float vein = exp(-split.x*106.) + .19*exp(-split.x*18.);
  float detail = exp(-chip.x*110.) * smoothstep(.39,.78,distortion);
  float light = (.37+.86*bell((p.x-.72)*3.))*(.25+frost);
  col += vec3(.02,.105,.19)*smoothstep(.58,.87,distortion+.15*frost);
  col += vec3(.31,.64,.86)*smoothstep(.85,.94,scratch)*smoothstep(.58,.8,frost)*smoothstep(.08,.28,h);
  col += vec3(.24,.68,.87) * (vein*.84 + detail*.43) * light * smoothstep(.02,.16,h);
  col += vec3(.07,.135,.25)*bell(h*59.);
  return col;
}
void main(){
  vec3 color = uv.y < horizon ? lake(uv) : ranges(uv, polarSky(uv));
  color += (hash(gl_FragCoord.xy)-.5)/180.;
  frag = vec4(color,1.);
}`;


// A folded ribbon of ice. Each rib goes up the front face, across the
// twisting crown and down the back. Ribs share vertices along the sheet.
function sculpt() {
  const points = [], triangles = [];
  const section = [
    [0,0],[.3,0],[.62,0],[.84,0],[1,0],
    [1,.12],[1,.24],[1,.36],[1,.5],[1,.64],[1,.76],[1,.88],
    [1,1],[.78,1],[.5,1],[0,1]
  ];
  const stride = section.length;
  for (let i=-64; i<=576; i++) {
    const u = i/512;
    for (let j=0; j<stride; j++) {
      const index = points.length/3;
      points.push(u,...section[j]);
      if (i===-64 || !j) continue;
      const a = index-stride-1;
      triangles.push(a,a+1,index, a,index,index-1);
    }
  }
  return {vertices:new Float32Array(points), indices:new Uint16Array(triangles)};
}

const iceVertex = `#version 300 es
precision highp float;
layout(location=0) in vec3 section;
uniform float history[41];
uniform vec2 tilt;
uniform float horizon, aspect, mobile, rise, mirror, center;
out vec3 world;
out vec4 local;
out float amplitude;
float bell(float v){return exp(-v*v);}
void main(){
  float x = section.x;
  float h = section.y;
  float across = section.z;
  // New sound reaches the edges of the handset first. The older bars form
  // outward-moving folds, with the back of the ridge trailing the front.
  float delay = max(0.,abs(x-center)-mix(.082,.215,mobile))*50.;
  float k = min(39.99,delay+across*2.);
  int i = int(k);
  float bar = mix(history[40-i],history[39-i],fract(k));
  float pulse = rise * (.25 + .53*bar + .22*history[40]);
  float turn = x*19.8 + .50 + .7*rise*(bar-.45);
  float crest = .5+.5*cos(turn + across*3.76);
  float ripple = .013+.023*bell((x-.134)*31.)+.082*bell((x-.31)*13.);
  float swell = .395*bell((x-.603)*8.7) + .765*smoothstep(.604,1.04,x);
  float profile = ripple+swell;
  float rest = .009 + .58*ripple + .33*swell;
  float wings = .79+.21*cos(11.*x+.45);
  float height = mix(rest + pulse*profile, (.133+.354*pulse)*wings,mobile);
  // Both crests stay above the frozen plane, including at zero input.
  float wave = height * (.25 + .75*crest + .285*sin(across*3.14));
  float count = mix(87.,32.,mobile);
  float rib = x*count + 1.65*sin(4.*x);
  float pleat = .5+.5*cos(rib*6.283185);
  float z = .867 + .235*across + .024*sin(x*10.2+1.) + .009*pleat;
  float y = h * wave * z * (1.-.044*(1.-pleat)*h);
  // Roll the fins over the crest, leaving a fine glass edge at the tips.
  float sweep = sin(11.*x + .28) * .075 + .092;
  float shift = y * (.032 + sweep*across + .061*h*sin(x*18.)+.009*pleat);
  float wx = (x-.5)*aspect*z + shift*min(aspect,1.);
  world = vec3(wx,y,z);
  local = vec4(rib,h,across,x);
  amplitude = bar*rise;
  float look = tilt.x*.118*min(1.,aspect);
  float px = wx-look;
  float depth = z - px*look*.4;
  float py = y*mirror-.11-.02*tilt.y;
  gl_Position = vec4(2.*(px/aspect + look*.64*depth),
                     2.*(py+(horizon-.5+.008*tilt.y)*depth),
                     1.16*depth-.72,depth);
}`;

const iceFragment = common + `
in vec3 world;
in vec4 local;
in float amplitude;
uniform float mirror;
uniform vec2 tilt;
void main(){
  vec3 N = normalize(cross(dFdx(world),dFdy(world)));
  if (N.z>0.) N=-N;
  float h = local.y;
  float across = local.z;
  float x = local.w;
  float bar = amplitude;
  float f = fract(local.x);
  float pixel = clamp(fwidth(local.x),.014,.26);
  float edge = 1.-smoothstep(0.,.012+pixel*.75,min(f,1.-f));
  float bevel = exp(-13.*f) + .46*exp(-16.*(1.-f));
  float gleam = pow(max(0.,dot(N,normalize(vec3(-.6+tilt.x*.42,.35,-.78)))),8.);
  float frost = n(vec2(local.x*.86,(h+across)*3.));
  float facet = .5+.5*cos((f-.15)*6.283185);
  float roll = h + across;
  float lip = bell((roll-1.)/(.014+.7*fwidth(roll)));
  float tip = bell((across-.46)/(.018+fwidth(across)));
  // Curves of light refract through the polished folds of each rib.
  float axis = roll - .042*(f-.5) + .023*frost - .09*bar;
  float band = axis-.56+.54*cos(22.*x-.7+.95*across+tilt.x*.5);
  float ray = axis-.59-.53*cos(18.6*x+.1+across);
  float blue = bell(band*5.);
  float cyan = bell(ray*8.);
  float source = .52+.48*cos(24.*x+4.8*h+tilt.x);
  vec3 color = vec3(.003,.016,.088) + vec3(.015,.049,.14)*facet;
  color += vec3(.018,.18,.44)*blue*(.32+frost+gleam);
  color += vec3(.014,.37,.48)*cyan*(.41+.62*source+.35*bar);
  color += vec3(.025,.14,.28)*gleam + vec3(.035,.17,.34)*bevel;
  color += vec3(.13,.53,.62)*(bell(band*28.)+bell(ray*29.))*(.42+.55*facet);
  color += vec3(.068,.48,.65)*exp(-14.*h)*(.24+source);
  color += vec3(.19,.13,.38)*h*h*h*(.38+facet)*(.4+across);
  color += vec3(.3,.58,.81)*edge*(.5+.5*frost);
  color += vec3(.43,.59,.8)*(lip+tip*.66)*(.55+.41*facet);
  // Fine lines of colour split near the fold like light inside a prism.
  float caustic = bell((band+.068+.09*pow(f,3.))*62.) + bell((ray-.052-.059*f)*70.);
  color += vec3(.14,.39,.52)*caustic*(.3+frost);
  color += vec3(.18,.19,.33)*bell((axis-1.-.18*facet)*9.)*(.25+gleam);
  if (mirror<0.) color *= vec3(.53,.74,.89)*(.88-.52*h);
  frag = vec4(color,1.);
}`;

const composite = common + `
uniform sampler2D landscape;
uniform sampler2D ice;
uniform float time, energy, rise, gesture, center;
uniform vec2 tilt;
in vec2 uv;
void main(){
  float x = uv.x;
  float lake = horizon - uv.y;
  vec2 p = vec2(x,uv.y);
  float foreground = smoothstep(.0,.31,lake);
  float drift = .0026*sin(time*.34) + tilt.x*.019;
  vec2 pan = vec2(drift*(.4+foreground), tilt.y*.012*(.46+foreground));
  vec2 q = (p-.5)*.954+.5+pan;
  vec3 col = texture(landscape,q).rgb;
  float sheen = bell((x-.7-.25*sin(time*.32)+tilt.x*.24)*7.);
  col += col * vec3(.15,.39,.32)*sheen*(.23+gesture*.37);
  // Thin shafts of light run along the aurora and return across the ice.
  float sweep = sin(x*7.8-time*.58+tilt.x*.86)*.5+.5;
  float rays = n(vec2((x+uv.y*.18)*91.-time*1.7,30.));
  float veil = bell((uv.y-.76+.09*sin(6.*x+.47*time))*7.);
  col += vec3(.014,.105,.133)*sweep*(.32+.68*rays)*veil*smoothstep(.23,.85,x);
  col += vec3(.02,.06,.08)*sheen*foreground*sweep;
  float front = .124 + .022*tilt.y;
  float reflected = smoothstep(front+.009,front+.045,lake);
  float scratch = n(p*vec2(46.,548.));
  vec2 distorted = vec2(.001,.004)*(scratch-.5)*reflected;
  vec4 layer = texture(ice,p+distorted);
  if (reflected>.0){
    vec2 stepY = vec2(.001,.009)*reflected;
    layer = .46*layer + .27*(texture(ice,p+distorted-stepY) + texture(ice,p+distorted+stepY));
  }
  float light = (1.+.19*energy+.21*gesture*sheen);
  float weight = .92-reflected*.27;
  col = col*(1.-layer.a*weight) + weight*light*layer.rgb;
  float distanceToPhone = length((p-vec2(center,horizon-.10))*vec2(aspect,1.));
  col += vec3(.012,.19,.25)*energy*bell(distanceToPhone*3.);
  col += vec3(.04,.13,.2)*rise*bell((lake-front)*37.)*(.3+.7*scratch);
  col *= 1.-.5*smoothstep(.18,.36,lake);
  frag = vec4(col,1.);
}`;


// Return a small drawing function to the handset's existing animation loop.
// No renderer, sensor, audio permission or timer is shared across pages.
function build(gl) {
  function compile(type, source) {
    const shader = gl.createShader(type);
    gl.shaderSource(shader,source);
    gl.compileShader(shader);
    return shader;
  }
  function program(vertex,fragment) {
    const id = gl.createProgram();
    for (const shader of [compile(gl.VERTEX_SHADER,vertex),compile(gl.FRAGMENT_SHADER,fragment)]) {
      gl.attachShader(id,shader);
      gl.deleteShader(shader);
    }
    gl.linkProgram(id);
    return id;
  }
  const sky = program(screen,landscape);
  const ridge = program(iceVertex,iceFragment);
  const finish = program(screen,composite);
  const programs = [sky,ridge,finish];
  const locations = new Map();
  for (const id of programs) {
    if (!gl.getProgramParameter(id,gl.LINK_STATUS)) {
      const log = gl.getAttachedShaders(id).map(shader => gl.getShaderInfoLog(shader)).join(' ');
      throw Error(log + gl.getProgramInfoLog(id));
    }
    const u = {};
    for (let i=0; i<gl.getProgramParameter(id,gl.ACTIVE_UNIFORMS); i++) {
      const name = gl.getActiveUniform(id,i).name;
      u[name.split('[')[0]] = gl.getUniformLocation(id,name);
    }
    locations.set(id,u);
  }
  function texture(unit, wrap) {
    gl.activeTexture(gl.TEXTURE0 + unit);
    const t = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D,t);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_S,wrap);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_T,wrap);
    return t;
  }
  // Seeded noise gives identical frost and stars after a resize/context restore.
  const pixels = new Uint8Array(256*256*4);
  let state = 12345;
  for (let i=0; i<pixels.length; i++) {
    state ^= state << 13; state ^= state >>> 17; state ^= state << 5;
    pixels[i] = state & 255;
  }
  texture(0,gl.REPEAT);
  gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA8,256,256,0,gl.RGBA,gl.UNSIGNED_BYTE,pixels);
  const depth = gl.createRenderbuffer();
  gl.bindRenderbuffer(gl.RENDERBUFFER,depth);
  function target(unit) {
    const tex = texture(unit,gl.CLAMP_TO_EDGE);
    const buffer = gl.createFramebuffer();
    gl.bindFramebuffer(gl.FRAMEBUFFER,buffer);
    gl.framebufferTexture2D(gl.FRAMEBUFFER,gl.COLOR_ATTACHMENT0,gl.TEXTURE_2D,tex,0);
    if (unit === 2) gl.framebufferRenderbuffer(gl.FRAMEBUFFER,gl.DEPTH_ATTACHMENT,gl.RENDERBUFFER,depth);
    return buffer;
  }
  const land = target(1);
  const bank = target(2);
  const ribbon = gl.createVertexArray();
  const geometry = sculpt();
  gl.bindVertexArray(ribbon);
  gl.bindBuffer(gl.ARRAY_BUFFER,gl.createBuffer());
  gl.bufferData(gl.ARRAY_BUFFER,geometry.vertices,gl.STATIC_DRAW);
  gl.enableVertexAttribArray(0);
  gl.vertexAttribPointer(0,3,gl.FLOAT,false,0,0);
  gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,gl.createBuffer());
  gl.bufferData(gl.ELEMENT_ARRAY_BUFFER,geometry.indices,gl.STATIC_DRAW);
  gl.bindVertexArray(null);
  let width, height, compact;
  function layout(w,h,small) {
    width=w; height=h; compact=small;
    gl.canvas.width=w;
    gl.canvas.height=h;
    gl.viewport(0,0,w,h);
    gl.bindRenderbuffer(gl.RENDERBUFFER,depth);
    gl.renderbufferStorage(gl.RENDERBUFFER,gl.DEPTH_COMPONENT16,w,h);
    for (const unit of [1,2]) {
      gl.activeTexture(gl.TEXTURE0+unit);
      gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA8,w,h,0,gl.RGBA,gl.UNSIGNED_BYTE,null);
      gl.bindFramebuffer(gl.FRAMEBUFFER,unit===1 ? land : bank);
      if (gl.checkFramebufferStatus(gl.FRAMEBUFFER)!==gl.FRAMEBUFFER_COMPLETE) throw Error('Ice render target unavailable');
    }
    for (const id of programs) {
      gl.useProgram(id);
      const u = locations.get(id);
      gl.uniform1f(u.horizon,small ? .267 : .325);
      if (u.mobile) gl.uniform1f(u.mobile,Number(small));
      if (u.aspect) gl.uniform1f(u.aspect,w/h);
    }
    gl.useProgram(finish);
    const output = locations.get(finish);
    gl.uniform1i(output.landscape,1);
    gl.uniform1i(output.ice,2);
    gl.bindFramebuffer(gl.FRAMEBUFFER,land);
    gl.useProgram(sky);
    gl.drawArrays(gl.TRIANGLES,0,3);
  }
  const history = new Float32Array(41);
  let rise = 0, last = 0, redraw = true, prevX, prevY;
  return function draw({w,h,small,center,x,y,gesture,energy,audio,bars,now,reset}) {
    if (reset) {
      rise = 0;
      history.fill(0);
    }
    if (w!==width || h!==height || small!==compact) {
      layout(w,h,small);
      redraw = true;
    }
    const elapsed = Math.min(now-last,100);
    last = now;
    const t = now*.001;
    const blend = 1.-Math.exp(-elapsed/170);
    rise += (Number(audio)-rise)*(1.-Math.exp(-elapsed/(audio ? 365 : 250)));
    if (!audio && rise<.001) rise=0;
    for (let i=0; i<history.length; i++) {
      if (audio) {
        // Soften the envelope along the sheet without erasing syllables.
        const left = bars[Math.max(0,i-1)], right = bars[Math.min(i+1,40)];
        history[i] += ((left+2*bars[i]+right)*.25-history[i])*blend;
      } else if (!rise) history[i]=0;
    }
    // Keep the last resting mesh in its framebuffer. Only audio, a camera
    // move or a resize needs another geometry and reflection pass.
    const turned = Math.abs(prevX-x)+Math.abs(prevY-y)>.0005;
    if (redraw || reset || turned || rise>0.) {
      prevX=x; prevY=y;
      redraw = rise>0.;
      gl.bindFramebuffer(gl.FRAMEBUFFER,bank);
      gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
      gl.useProgram(ridge);
      const u=locations.get(ridge);
      gl.uniform1fv(u.history,history);
      gl.uniform1f(u.rise,rise);
      gl.uniform1f(u.center,center);
      gl.uniform2f(u.tilt,x,y);
      gl.bindVertexArray(ribbon);
      gl.enable(gl.DEPTH_TEST);
      for (const side of [-1,1]) {
        gl.uniform1f(u.mirror,side);
        gl.drawElements(gl.TRIANGLES,geometry.indices.length,gl.UNSIGNED_SHORT,0);
      }
      gl.disable(gl.DEPTH_TEST);
      gl.bindVertexArray(null);
    }
    gl.bindFramebuffer(gl.FRAMEBUFFER,null);
    gl.useProgram(finish);
    const u = locations.get(finish);
    gl.uniform2f(u.tilt,x,y);
    gl.uniform1f(u.gesture,gesture);
    gl.uniform1f(u.energy,energy);
    gl.uniform1f(u.rise,rise);
    gl.uniform1f(u.center,center);
    gl.uniform1f(u.time,t);
    gl.drawArrays(gl.TRIANGLES,0,3);
  };
}

window.createIceField = function(canvas) {
  if (!canvas) return null;
  const art = canvas.parentElement;
  const gl = canvas.getContext('webgl2',{alpha:false, depth:false, antialias:false, powerPreference:'low-power'});
  if (!gl) return null;
  let draw, failed = false, reset = true;
  function hide() {
    reset = true;
    art.removeAttribute('data-rendered');
  }
  canvas.addEventListener('webglcontextlost', event => {
    event.preventDefault();
    draw = null;
    hide();
  });
  canvas.addEventListener('webglcontextrestored', () => { failed = false; });
  const view = {};
  function size() {
    const w = art.clientWidth, h = art.clientHeight;
    const scale = Math.min(devicePixelRatio || 1, Math.sqrt(1800000 / Math.max(1,w*h)), 2240 / Math.max(w,h));
    view.w = Math.max(1,Math.round(w*scale));
    view.h = Math.max(1,Math.round(h*scale));
    view.small = matchMedia('(max-width:740px)').matches;
    const bounds = document.querySelector('.hardware').getBoundingClientRect();
    view.center = (bounds.left + bounds.width/2) / Math.max(w,1);
  }
  size();
  new ResizeObserver(size).observe(art);
  return {
    paint(now,x,y,gesture,energy,audio,bars) {
      if (failed || gl.isContextLost()) return;
      try {
        if (!draw) draw = build(gl);
        draw({...view,now,x,y,gesture,energy,audio,bars,reset});
        if (reset) art.setAttribute('data-rendered','');
        reset = false;
      } catch (error) {
        failed = true;
        hide();
        console.warn('PocketMic is using the still ice scene.',error);
      }
    },
    hide
  };
};
})();
