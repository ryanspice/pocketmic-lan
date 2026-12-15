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
  color += vec3(.21,.29,.38)*bell(h*11.)*sun;
  color += vec3(.25,.13,.2)*bell(h*15.)*bell((u-.54)*4.);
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
    float mass = .021 + .085*bell((p.x-.98)*7.) + .047*bell((p.x-.54)*8.)
                  + .045*bell((p.x-.03)*6.);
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
    sky = mix(sky,ridge, .58+.19*layer);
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


// A field of split, leaning ice fins. Each has an irregular six-sided
// footprint, a sheared shoulder and sloping crown. The same vertices are
// drawn upright and reflected across the lake.
function sculpt() {
  const points = [];
  let seed = 152934;
  const random = () => (seed = Math.imul(seed,1664525) + 1013904223 >>> 0) / 4294967296;
  for (let row = 0; row < 3; row++) {
    const count = [91, 64, 119][row];
    for (let i = -12; i < count+11; i++) {
      const u = (i + random()*.44) / count;
      const width = (.91 + random()*.86) / count;
      const z = 1.24 - .205*row + .05*Math.sin(u*15.+row) + .065*random();
      const thickness = .07 + random()*.106;
      const variation = random();
      const peak = (.78 + random()*.28) * [1,.77,.395][row];
      const slope = random()-.5;
      const lean = .034 + random()*.143;
      const ring = [];
      for (let j=0; j<6; j++) {
        const a = (j + .3*random()) * Math.PI/3;
        ring.push([Math.cos(a) * (.42+.19*random()), Math.sin(a)*.52, random()]);
      }
      function vertex(j,section) {
        const [dx,dz,rough] = ring[j%6];
        const height = [0, .43+.37*rough, .88+.157*rough+dx*slope*.27+dz*.128][section];
        const radius = [1.43,1.18,.77][section];
        return [dx*width*radius, height, dz*thickness*radius, u, z, peak, lean, variation, j/6, row];
      }
      for (let j=0; j<6; j++) {
        for (let k=0; k<2; k++) {
          const a = vertex(j,k), b = vertex(j+1,k);
          const c = vertex(j,k+1), d = vertex(j+1,k+1);
          points.push(...a,...b,...c,...c,...b,...d);
        }
        if (j>0 && j<5) points.push(...vertex(0,2),...vertex(j,2),...vertex(j+1,2));
      }
    }
  }
  return new Float32Array(points);
}

const iceVertex = `#version 300 es
precision highp float;
layout(location=0) in vec3 offset;
layout(location=1) in vec4 body;
layout(location=2) in vec3 detail;
uniform float history[41];
uniform vec2 tilt;
uniform float horizon, aspect, mobile, rise, mirror, center;
out vec3 world;
out vec4 local;
out float amplitude;
float bell(float v){ return exp(-v*v); }
void main(){
  float x = body.x;
  float distanceToPhone = abs(x-center);
  float sampleIndex = min(39.99, max(0.,distanceToPhone-mix(.08,.22,mobile))*51. + detail.z*1.12);
  int index = int(sampleIndex);
  float bar = mix(history[40-index],history[39-index],fract(sampleIndex));
  float left = .04 + .077*bell((x-.204)*12.) + .076*bell((x-.39)*18.);
  float crest = .425*bell((x-.59)*9.) + .254*bell((x-.72)*13.) +
                .66*bell((x-1.03)*6.6) + .27*bell((x-.92)*13.);
  float narrow = .28*bell((x-.02)*4.) + .32*bell((x-.99)*4.8) + .1;
  float profile = mix(left+crest,narrow,mobile);
  float surface = .89 + .08*sin(x*53. + detail.z*.9) + .05*sin(x*117.);
  float size = rise * body.z * profile * surface * (.46+.62*bar+.38*history[40]);
  float y = offset.y*size;
  float z = body.y + offset.z + y*(detail.x-.6)*.2;
  float wx = (x-.5)*aspect*body.y + offset.x*aspect*body.y +
             y*body.w*(.25+cos(x*16.)) + y*.084 + y*y*.087;
  world = vec3(wx,y,z);
  local = vec4(detail.xy,offset.y,detail.z);
  amplitude = bar;
  // Orbit a little around the rear bank. Near ridges move faster than distant ice.
  float look = tilt.x*.112*min(1.,aspect);
  float px = wx - look;
  float depth = z - px*look*.4;
  float py = y*mirror - .11 - .02*tilt.y;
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
  // Flat normals keep each real fracture face visible in the reflected pass.
  vec3 N = normalize(cross(dFdx(world),dFdy(world)));
  if (N.z > 0.) N = -N;
  float h = local.z;
  float seed = local.x;
  float facet = fract(local.y*6.);
  float rim = pow(sat(1.-abs(N.z)),2.);
  float light = max(0.,dot(N,normalize(vec3(-.74,.55,-.32))));
  float glint = pow(max(0.,dot(N,normalize(vec3(.58+tilt.x*.46,.14,-.79)))),14.);
  float across = local.y*6.+seed*14.;
  vec2 p = vec2(across*4., h*6.+seed*79.);
  float fractures = cloud(p*vec2(1.,.72));
  float filament = n(p*vec2(4.,.52));
  float caustic = bell((h-.26-.11*sin(across*1.6+fractures)-.13*amplitude)*8.);
  float edge = 1.-smoothstep(.0,min(.24,fwidth(local.y)*4.4+.016),min(facet,1.-facet));
  float frost = smoothstep(.73,.99,h+.24*(fractures-.45));
  float seams = max(0.,1.-31.*abs(fract(.44*h+world.x*7.+.19*fractures+.16*seed)-.5));
  float bands = n(vec2(world.x*8.,(world.y+world.x*.24)*197.+fractures*3.));
  float scatter = (.22+.76*light)*(.57+.48*fractures)+glint*.47;
  vec3 base = mix(vec3(.008,.05,.25),vec3(.016,.22,.58),seed);
  vec3 color = base * (.55 + scatter);
  color += vec3(.018,.45,.58) * scatter * (1.-h*.9);
  color += vec3(.035,.28,.36)*caustic*(.35+filament);
  color += vec3(.12,.37,.58) * (rim*.52+glint) * (.44+.56*fractures);
  color += vec3(.31,.44,.63) * edge * (.18+.55*filament);
  color += vec3(.19,.35,.52) * pow(filament,5.) * (.54+.46*fractures);
  color *= .78+.34*fractures+.14*bands;
  color += vec3(.14,.32,.34)*seams*(.12+filament*.71);
  color += vec3(.28,.36,.55)*frost*(.32+light);
  color += vec3(.39,.55,.72)*smoothstep(.91,1.01,h)*(.38+filament*.48);
  color *= (.95-.08*local.w);
  color += vec3(.14,.29,.49) * exp(-h*12.);
  if (mirror<0.) color *= vec3(.51,.68,.82) * (1.-.46*h);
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
  float front = .11 + .02*tilt.y;
  float reflected = smoothstep(front+.009,front+.045,lake);
  float scratch = n(p*vec2(46.,548.));
  vec2 distorted = vec2(.002,.006)*(scratch-.5)*reflected;
  vec4 layer = rise>.0 ? texture(ice,p+distorted) : vec4(0.);
  if (reflected>.0 && rise>.001){
    vec2 stepY = vec2(.001,.009)*reflected;
    layer = .46*layer + .27*(texture(ice,p+distorted-stepY) + texture(ice,p+distorted+stepY));
  }
  float light = (1.+.19*energy+.21*gesture*sheen);
  float weight = smoothstep(.0,.18,rise) * (1.-reflected*.24);
  col = col*(1.-layer.a*weight) + weight*light*layer.rgb;
  float distanceToPhone = length((p-vec2(center,horizon-.10))*vec2(aspect,1.));
  col += vec3(.012,.19,.25)*energy*bell(distanceToPhone*3.);
  col += vec3(.04,.13,.2)*rise*bell((lake-front)*37.)*(.3+.7*scratch);
  col *= 1.-.28*smoothstep(.18,.36,lake);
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
  const rock = gl.createVertexArray();
  const geometry = sculpt();
  gl.bindVertexArray(rock);
  gl.bindBuffer(gl.ARRAY_BUFFER,gl.createBuffer());
  gl.bufferData(gl.ARRAY_BUFFER,geometry,gl.STATIC_DRAW);
  for (const [index,size,offset] of [[0,3,0],[1,4,3],[2,3,7]]) {
    gl.enableVertexAttribArray(index);
    gl.vertexAttribPointer(index,size,gl.FLOAT,false,40,offset*4);
  }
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
  let rise = 0, last = 0;
  return function draw({w,h,small,center,x,y,gesture,energy,audio,bars,now,reset}) {
    if (reset) {
      rise = 0;
      history.fill(0);
    }
    if (w!==width || h!==height || small!==compact) layout(w,h,small);
    const elapsed = Math.min(now-last,100);
    last = now;
    const t = now*.001;
    const blend = 1.-Math.exp(-elapsed/125);
    rise += (Number(audio)-rise)*(1.-Math.exp(-elapsed/(audio ? 365 : 250)));
    if (!audio && rise<.001) rise=0;
    for (let i=0; i<history.length; i++) {
      if (audio) history[i] += (bars[i]-history[i])*blend;
      else if (!rise) history[i]=0;
    }
    if (rise>0.) {
      gl.bindFramebuffer(gl.FRAMEBUFFER,bank);
      gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
      gl.useProgram(ridge);
      const u=locations.get(ridge);
      gl.uniform1fv(u.history,history);
      gl.uniform1f(u.rise,rise);
      gl.uniform1f(u.center,center);
      gl.uniform2f(u.tilt,x,y);
      gl.bindVertexArray(rock);
      gl.enable(gl.DEPTH_TEST);
      for (const side of [-1,1]) {
        gl.uniform1f(u.mirror,side);
        gl.drawArrays(gl.TRIANGLES,0,geometry.length/10);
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
