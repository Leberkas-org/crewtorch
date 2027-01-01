const $=(q,r=document)=>[...r.querySelectorAll(q)],say=(en,de)=>document.documentElement.lang==='de'?de:en;
const xs=[56,172,288,404],colors=['#1F74A8','#7350BD','#B3402E','#0F7A7A'];
// Up to the online game, and down to the server.
const plays=['M56 157V117Q56 105 68 105H188Q200 105 200 93V80','M172 157V140Q172 128 184 128H208Q220 128 220 116V80','M288 157V140Q288 128 276 128H252Q240 128 240 116V80','M404 157V117Q404 105 392 105H272Q260 105 260 93V80'];
const cables=['M56 236V276Q56 288 68 288H188Q200 288 200 300V325','M172 236V252Q172 264 184 264H208Q220 264 220 276V325','M288 236V252Q288 264 276 264H252Q240 264 240 276V325','M404 236V276Q404 288 392 288H272Q260 288 260 300V325'];
const disk='<path d="M-20-23H13L23-13V20Q23 23 20 23H-20Q-23 23-23 20V-20Q-23-23-20-23Z" fill="#FF5A1F"/><rect x="-11" y="-23" width="20" height="14" fill="#fff"/><rect x="2" y="-20" width="4" height="8" fill="#FF5A1F"/><rect x="-14" y="1" width="28" height="22" fill="#fff"/><path d="M-9 8H9M-9 15H5" stroke="#FF5A1F" stroke-width="3"/>';
const draw=(svg,host,on,free)=>{const dots=i=>i===free?'stroke-dasharray="1 11"':'';
svg.innerHTML=plays.map((d,i)=>`<path class="wire" d="${d}" ${dots(i)}/>${i===free?'':`<path class="play" data-i="${i}" d="${d}"/>`}`).join('')+cables.map((d,i)=>`<path class="cable" d="${d}" ${dots(i)}/>`).join('')
+'<g class="moving" visibility="hidden" pointer-events="none"><g transform="scale(.6)">'+disk+'</g></g>'
+'<path class="box" d="M160 88A27 27 0 0 1 157 34A36 36 0 0 1 222 20A30 30 0 0 1 273 31A29 29 0 0 1 303 88Z"/><text x="230" y="64">'+say('Online game','Online-Spiel')+'</text>'
+'<g transform="translate(230 360)"><rect class="box" x="-92" y="-36" width="184" height="72" rx="9"/><g transform="translate(-58 0) scale(.95)">'+disk+'</g><text x="26" y="-3">Crewtorch</text><text x="26" y="16">'+say('server','Server')+'</text><circle cx="77" cy="22" r="4.5" fill="#2E9E6B"/></g>'
+xs.map((x,i)=>`<g class="pc${i===free?' free':''}" ${svg.id==='home-net'?`role="button" tabindex="0" aria-label="${say(`Let friend ${i+1} host`,`Freund ${i+1} hosten lassen`)}"`:''} transform="translate(${x} 192)"><path class="stand" d="M0 33V44M-17 44H17"/><rect class="box" x="-49" y="-34" width="98" height="68" rx="8"/>${i===free?'<text y="6" font-size="18">'+say('You','Du')+'</text>':`<rect class="screen" x="-42" y="-27" width="84" height="54" rx="3"/><g class="user" fill="${colors[i]}" transform="scale(.77)"><circle cy="-13" r="13"/><path d="M-25 35V30A22 22 0 0 1 -3 8H3A22 22 0 0 1 25 30V35Z"/></g><g class="cut"><path d="M-17-5A25 25 0 0 1 17-5M-11 2A16 16 0 0 1 11 2M-5 9A7.500 7.500 0 0 1 5 9"/><circle cy="15" r="2.500"/><path class="gap" d="M-15-17L17 15"/><path d="M-17-15L15 17"/></g>`}<g class="tag"><rect x="-37" y="-58" width="74" height="25" rx="6"/><text y="-40">${say('Hosting','Hostet')}</text></g><g class="away"><rect x="-37" y="-62" width="74" height="24"/><text y="-44">Offline</text></g></g>`).join('');mark(svg,host,on)};
const mark=(svg,host,on)=>{$('.pc',svg).forEach((e,i)=>{e.classList.toggle('host',i===host);e.classList.toggle('off',!on.includes(i)&&!e.classList.contains('free'))});
$('.cable',svg).forEach((e,i)=>e.classList.toggle('host',i===host));for(const c of['.wire','.cable'])$(c,svg).forEach((e,i)=>e.classList.toggle('idle',!on.includes(i)&&!e.hasAttribute('stroke-dasharray')));$('.play',svg).forEach(e=>e.classList.toggle('on',host>=0&&on.includes(+e.dataset.i)))};
const calm=matchMedia('(prefers-reduced-motion:reduce)');
// Every scene: who hosts (-1 is nobody) and who is online.
const start=(net,scenes,free)=>{
let at=calm.matches?1:0,[host,on]=scenes[at],busy=false,rested=0,wanted=-1;draw(net,host,on,free);net.removeAttribute('hidden');
const travel=(i,back)=>new Promise(done=>{const path=$('.cable',net)[i],m=$('.moving',net)[0],len=path.getTotalLength(),t0=performance.now();m.setAttribute('visibility','visible');
const step=now=>{const t=Math.min(1,Math.max(0,(now-t0)/750)),e=t*t*(3-2*t),q=path.getPointAtLength(len*(back?1-e:e));m.setAttribute('transform',`translate(${q.x} ${q.y})`);if(t<1)requestAnimationFrame(step);else{m.setAttribute('visibility','hidden');done()}};requestAnimationFrame(step)});
// The save goes to the server first, and from there to whoever hosts next.
const show=async(i,then)=>{if(busy)return;busy=true;const move=!calm.matches&&i!==host;
if(move&&host>=0)await travel(host);if(i!==host)host=-1;on=then;mark(net,host,on);if(move&&i>=0)await travel(i,true);host=i;mark(net,host,on);busy=false;rested=0;if(wanted>=0){const w=wanted;wanted=-1;hand(w)}};
// Whoever is chosen while the save is moving has to wait for it.
const hand=i=>{if(busy)wanted=i;else if(i!==host)show(i,[...new Set([...on,i])])};
if(free===undefined)$('.pc',net).forEach((g,i)=>{g.onclick=()=>hand(i);g.onkeydown=e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();hand(i)}}});
// Goes on by itself, but waits while somebody points at the picture, uses the keyboard in it or cannot see it.
setInterval(()=>{if(busy||calm.matches||document.hidden||!net.getClientRects().length||net.matches(':hover')||net.querySelector(':focus-visible'))return;
rested+=250;if(rested>=2500){at=(at+1)%scenes.length;show(...scenes[at])}},250)};
const home=$('#home-net')[0],invite=$('#invite-net')[0];
if(home)start(home,[[0,[0,1,2,3]],[3,[1,2,3]],[-1,[]],[1,[0,1]],[2,[0,2,3]]]);
if(invite)start(invite,[[0,[0,1,2]],[1,[1,2]],[-1,[]],[2,[0,2]]],3);

// The code of an invite stands behind the #. It is only read here and never sent.
const copy=$('#copy')[0];
if(copy){
const look=()=>{const whole=location.hash.length>1;$('#with-code')[0].hidden=!whole;$('#without-code')[0].hidden=whole;$('#by-hand')[0].hidden=true;copy.hidden=!whole;
// The other language needs the code too, and it is not part of the address that the server knows.
const other=$('a[hreflang]')[0];other.href=other.href.split('#')[0]+location.hash};
look();addEventListener('hashchange',look);
let back;const label=copy.textContent;
copy.onclick=async()=>{clearTimeout(back);
try{await navigator.clipboard.writeText(location.href.replace(/\/(de|en)(?=#)/,''));copy.textContent=say('Copied','Kopiert');back=setTimeout(()=>copy.textContent=label,2500)}
catch{copy.hidden=true;$('#by-hand')[0].hidden=false}};
}
