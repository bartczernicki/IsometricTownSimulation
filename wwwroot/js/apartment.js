import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { box, rounded, cylinder, sphere, beam } from './world.js';
import { createCharacter } from './life.js';
import { batchFurniture } from './interiors.js';
import { animateActivity } from './activity-poses.js';

// Permute the unit numbers with a stride coprime to 48. Every court keeps
// exactly sixteen two-bedroom homes regardless of the population setting.
export function dwelling(seed, home, unit) {
    const code = Math.imul(seed ^ (Number(home.slice(5)) * 157 + unit * 31), 0x45d9f3b) >>> 0;
    const bedrooms = (unit * 17 + codeForCourt(seed, home)) % 48 < 16 ? 2 : 1;
    return { bedrooms, code, width: bedrooms === 2 ? 8.6 : 6.75, depth: bedrooms === 2 ? 7.85 : 7.2 };
}
function codeForCourt(seed, home) { return ((seed + 7 * Number(home.slice(5))) % 48 + 48) % 48; }

const walnut = '#714638', pine = '#b77b4f', ivory = '#f6e8c8', iron = '#394a45', brass = '#c09046';
function furniture(scene, plan) {
    const { bedrooms, code, width, depth } = plan;
    const mirror = code & 1 ? -1 : 1;
    const root = new THREE.Group();
    const shell = new THREE.Group();
    shell.scale.x = mirror;
    scene.add(shell);
    const fabric = ['#437469','#8e3e3c','#c47743','#506a88','#668159','#b88365'][(code >>> 2) % 6];
    const wallpaper = ['#d3dfb5','#e3ae89','#a9c8b9','#eed292','#b9cbd2'][(code >>> 7) % 5];
    const wood = code & 128 ? '#bf865e' : '#c6986a';
    const x = width / 2, z = depth / 2;
    function group(parent, x, y, z, yaw = 0) {
        const p = new THREE.Group();
        p.position.set(x, y, z);
        p.rotation.y = yaw;
        parent.add(p);
        return p;
    }
    const leg = (parent, a, b, h) => box(parent, walnut, a, h/2, b, .068, h, .068);
    const porcelain = '#f5edd6';
    const lino = '#8baba2';
    const half = Math.PI / 2;
    rounded(root, iron, 0, -.24, 0, width + .38, .33, depth + .38);
    box(root, walnut, 0, -.085, 0, width + .16, .15, depth + .16);
    for (let i = 0; i < 26; i++)
        box(root, i % 3 ? wood : '#b78357', 0, -.03, -z + (i+.5)*depth/26, width, .06, depth/26 - .009);

    function wall(cx, cz, length, yaw, color, height = 1.1) {
        const w = group(root, cx, 0, cz, yaw);
        box(w, color, 0, height/2, 0, length, height, .105);
        box(w, ivory, 0, .095, .003, length, .19, .14);
        box(w, walnut, 0, height, 0, length + .02, .075, .135);
        return w;
    }
    const back = wall(0, -z, width, 0, wallpaper, 2.72);
    for (let i = .16; i < width; i += .21)
        box(back, ivory, i-x, 1.4, .055, .012, 2.48, .008);
    for (const side of [-1,1]) {
        wall(side*x, -z/2, z, -side*half, wallpaper, 2.05);
        wall(side*x, z/2, z, -side*half, wallpaper, .54);
    }
    function windowAt(offset) {
        const frame = group(back, offset, 1.64, .11);
        box(frame, ivory, 0, 0, 0, 1.62, 1.64, .08);
        box(frame, '#97bdc3', 0, 0, .045, 1.42, 1.42, .03);
        for (let a = 0; a < 2; a++) {
            box(frame, ivory, 0, 0, .069, a ? 1.47 : .055, a ? .055 : 1.47, .04);
            for (const s of [-1,1]) rounded(frame, fabric, s*(.74-a*.108), -.02, .1+a*.025, .16, 1.72, .105);
        }
        box(frame, ivory, 0, -.79, .13, 1.77, .09, .32);
        box(frame, fabric, 0, .79, .14, 1.78, .21, .16);
    }
    function carpet(cx, cz, w, d) {
        for (let i = 0; i < 3; i++)
            box(root, i === 1 ? '#e7c381' : fabric, cx, .009 + .006*i, cz, w - .145*i, .014, d - .145*i);
        for (const s of [-1,0,1])
            box(root, '#ecd19b', cx+s*w*.23, .032, cz, .29, .009, .29, .785);
    }
    function bedside(a, b) {
        const p = group(root,a,0,b);
        box(p, walnut, 0,.35,0,.55,.7,.52);
        for (let i=0; i<2; i++) {
            box(p, pine, 0,.2+i*.3,.27,.48,.255,.04);
            sphere(p, brass, 0,.2+i*.3,.326,.045);
        }
        cylinder(p, brass, 0,.88,0,.047,.38);
        cylinder(p, '#f2c478', 0,1.14,0,.222,.28);
    }
    function bed(cx, w, main) {
        const p = group(root, cx, 0, -z+1.32);
        rounded(p, walnut, 0,.29,0,w,.41,2.18);
        rounded(p, walnut, 0,.64,-1.07,w+.04,1.15,.13);
        rounded(p, ivory, 0,.56,0,w,.26,2.14);
        rounded(p, main ? fabric : '#7286a5', 0,.67,.29,w+.03,.133,1.6);
        for (const dz of [.58,.73]) box(p, '#f7dfaa', 0,.74,dz,w,.016,.066);
        rounded(p, '#fff7df', 0,.76,-.765,w*.82,.21,.45);
        for (const s of [-1,1]) sphere(p, brass, s*w*.46,1.23,-1.07,.071);
        windowAt(cx);
        bedside(cx-w/2-.37,-z+.69);
    }

    // Bedrooms at the back open onto a clear central passage. Alter room
    // widths, orientation and furnishings without moving furniture into doors.
    const partition = bedrooms === 2 ? -1.03 + ((code >>> 10) % 5)*.095 : .43 + ((code >>> 12) % 4)*.13;
    const pillow = (-x+partition)*.5+.21;
    bed(pillow, 1.56, true);
    wall(partition,-z/2-.08,z-.16,half,ivory);
    wall(-x+1, -.15, 2,0,wallpaper);
    if (bedrooms === 2) {
        const wardrobe = group(root,-x+.39,0,-.93,half);
        rounded(wardrobe,walnut,0,.89,0,1.22,1.78,.59);
        for (const s of [-1,1]) {
            box(wardrobe,pine,s*.29,.89,.302,.55,1.58,.04);
            sphere(wardrobe,brass,s*.071,.95,.35,.042);
        }
        const right = x - 2.03;
        bed((partition+right)/2+.24,1.21,false);
        wall(right,-z/2-.08,z-.16,half,ivory);
        wall(right-.84,-.15,1.68,0,wallpaper);
    } else {
        const desk = group(root, -x+.44,0,-.92,half);
        for (const s of [-1,1]) for (const t of [-1,1]) leg(desk,s*.52,t*.25,.8);
        box(desk, walnut, 0,.82,0,1.22,.08,.68);
        box(desk, ivory, 0,.875,0,.44,.02,.48,.16);
        cylinder(desk,iron,.36,.96,0,.09,.16);
    }
    const bath = group(root,x-1.04,0,-z+1.51);
    const bw = bedrooms === 2 ? 1.92 : 2.17;
    box(bath, '#cce2d8',0,.014,0,bw,.027,2.87);
    wall(x-.56,-.17,1.12,0,ivory);
    rounded(bath,porcelain,0,.31,-.93,1.72,.62,.75);
    rounded(bath,lino,0,.617,-.93,1.51,.06,.54);
    cylinder(bath,brass,.66,.69,-1.17,.048,.23);
    cylinder(bath,porcelain,.55,.38,.8,.18,.76);
    sphere(bath,porcelain,.55,.81,.8,.37,.12,.29);
    rounded(bath,porcelain,.71,.58,-.07,.22,.8,.46);
    sphere(bath,porcelain,.43,.36,-.07,.38,.22,.25);
    sphere(bath,lino,.4,.562,-.07,.26,.035,.18);

    // Enamel range, icebox, sink and a small kitchen table.
    const kitchen = group(root,x-1.02,0,z/2+.04);
    for(let i=0;i<5;i++) for(let j=0;j<8;j++)
        box(kitchen,(i+j)%2 ? ivory : lino,(i-2)*.4,.016,(j-3.5)*.398,.399,.025,.397);
    const run = group(kitchen,.51,0,0,-half);
    rounded(run,'#f1e2c3',-1.07,.94,0,.84,1.85,.73);
    for (const y of [.46,1.36]) rounded(run,brass,-1.33,y,.39,.08,.23,.065);
    box(run,iron,-1.07,1.17,.367,.81,.022,.021);
    box(run,'#57837c',.38,.49,0,1.95,.95,.75);
    box(run,ivory,.38,.99,0,2.02,.085,.84);
    for (const dx of [-.32,.09]) for (const dz of [-.19,.19]) cylinder(run, iron,dx,1.043,dz,.14,.036);
    rounded(run,iron,-.12,.57,.39,.71,.52,.06);
    box(run,brass,-.12,.8,.451,.6,.041,.09);
    rounded(run,'#96b9b1',.89,1.044,0,.65,.033,.49);
    beam(run,iron,[.89,1,-.31],[.89,1.32,-.31],.027);
    beam(run,iron,[.89,1.32,-.31],[.89,1.32,-.06],.027);
    const table = group(root, x-2.26,0,z-1.07);
    cylinder(table,walnut,0,.4,0,.097,.83);
    cylinder(table,ivory,0,.84,0,.62,.085);
    cylinder(table, '#9f5539', 0,.955,0,.202,.17);
    for(const a of [-.12,.12,0]) sphere(table,a ? '#b64d37' : '#efa432',a,1.07,a ? 0 : .115,.104);

    for (const yaw of [0, half]) {
        const chair = group(table,-Math.sin(yaw)*.78,0,-Math.cos(yaw)*.78,yaw);
        for (const s of [-1,1]) for (const t of [-1,1]) leg(chair,s*.208,t*.2,.46);
        rounded(chair,walnut,0,.47,0,.55,.08,.53);
        rounded(chair,fabric,0,.533,0,.5,.065,.47);
        for (const s of [-1,1]) box(chair,walnut,s*.204,.768,-.21,.061,.58,.063);
        rounded(chair,wood,0,.985,-.21,.5,.22,.057);
    }
    const sofaX = -x+1.54;
    carpet(sofaX,2.19,2.52,2.02);
    const sofa = group(root,sofaX,0,.7);
    for (const s of [-1,1]) for (const t of [-1,1]) leg(sofa,s*1.03,t*.35,.28);
    rounded(sofa,fabric,0,.36,0,2.29,.4,.95);
    rounded(sofa,fabric,0,.75,-.37,2.3,.91,.29);
    for (const s of [-1,1]) {
        rounded(sofa,fabric,s*1.09,.56,.02,.25,.64,1.02);
        rounded(sofa,'#edc997',s*.68,.828,-.086,.43,.464,.22).rotation.z=s*.15;
    }
    const radio = group(root,-x+.47,0,2.99,half);
    box(radio,walnut,0,.45,0,.86,.84,.56);
    rounded(radio,pine,0,1.17,0,.79,.63,.48);
    for(let i=0;i<5;i++) box(radio,iron,0,1.17+i*.053,.243,.64,.027,.022);
    for(const s of [-1,1]) cylinder(radio,brass,s*.21,1.04,.27,.066,.068).rotation.x=half;
    box(radio,ivory,0,1.04,.267,.22,.066,.024);
    if(bedrooms === 2) {
        const hutch = group(root,.18,0,.53);
        box(hutch,walnut,0,.67,0,.91,1.34,.35);
        for(let row=0;row<3;row++) for(let j=0;j<6;j++)
            box(hutch,[fabric,'#f3d59d','#4a6861','#b76e48'][(j+row+code)%4],(j-2.5)*.129,.31+.37*row,.18,.1,.27,.18);
    }
    const phone = group(root,sofaX+1.58,0,.78);
    box(phone,walnut,0,.38,0,.59,.76,.59);
    rounded(phone,iron,0,.84,0,.4,.14,.285);
    cylinder(phone,ivory,0,.93,.06,.101,.024);
    rounded(phone,iron,0,.99,-.046,.5,.077,.104);
    for(let i=0;i<8;i++) sphere(phone,iron,Math.sin(i*.785)*.072,.947,.06+Math.cos(i*.785)*.072,.018);
    // A little personal still life, generated from this particular address.
    const picture = group(root,-x+.09,1.4,-1.32,half);
    box(picture,walnut,0,0,0,1.21,.83,.071);
    box(picture,'#91bec6',0,0,.044,1.06,.68,.031);
    sphere(picture,'#ffda84',.2,.13,.074,.13,.13,.012);
    sphere(picture,fabric,-.17,-.16,.076,.35,.155,.016);
    const planter = group(root,x-.5,0,z-.36);
    cylinder(planter,'#b55b40',0,.31,0,.21,.57);
    for(let i=0; i<5+code%4;i++) {
        const a = i*2.4;
        const leaf = sphere(planter,'#4c784b',.14*Math.cos(a),.69+i*.057,.14*Math.sin(a),.095,.28,.082);
        leaf.rotation.z = .71*Math.cos(a);
    }
    // Keep the room's reflection on the outer group. Instance transforms
    // must have a positive determinant for lighting and face culling.
    const paint = new THREE.MeshStandardMaterial({ roughness: .78 });
    batchFurniture(root, shell, paint);
    return { sofaX: mirror*sofaX, bedX: mirror*pillow, bedZ: -z+1.32, mirror, dispose() {
        for (const instance of shell.children) instance.dispose();
        paint.dispose();
    } };
}

// The room uses a second scene and the existing WebGL context. Only one
// address is furnished at a time, with no extra simulation or window lights.
export function showApartment(state, id, wake) {
    const { home, unit } = state.world.address.byResident[id];
    const plan = dwelling(state.world.seed, home.id, unit);
    const scene = new THREE.Scene();
    const camera = new THREE.OrthographicCamera(-6, 6, 6, -6, .1, 100);
    camera.position.set(4.1, 13, 12);
    const controls = new OrbitControls(camera, state.renderer.domElement);
    controls.target.set(0,.75,0);
    controls.enablePan = false;
    controls.minPolarAngle = .08;
    controls.maxPolarAngle = 1.27;
    controls.minZoom = .65;
    controls.maxZoom = 3.5;
    controls.update();
    controls.addEventListener('change', wake);
    state.controls.enabled = false;
    scene.background = new THREE.Color('#244943');
    const daylight = new THREE.HemisphereLight('#fff4d8', '#dea371', 1.86);
    const sun = new THREE.DirectionalLight('#ffe4c4', 2.48);
    sun.position.set(-4,9,5);
    sun.castShadow = true;
    sun.shadow.mapSize.set(1024,1024);
    Object.assign(sun.shadow.camera, {left:-7,right:7,top:7,bottom:-7,near:.1,far:40});
    sun.shadow.normalBias = .024;
    sun.shadow.bias = -.0003;
    const lamp = new THREE.PointLight('#ffb455', 0, 8, 2);
    scene.add(daylight,sun,lamp);
    const layout = furniture(scene, plan);
    lamp.position.set(layout.sofaX, 2.22, 1.04);
    const data = state.snapshot.neighbors[id];
    const actor = createCharacter(state.world, data, false);
    scene.add(actor.group);
    actor.umbrella.visible = false;
    for (const part of actor.hat) part.visible = false;
    if (actor.prop) actor.prop.visible = false;
    const book = new THREE.Group();
    box(book, '#683c2d',0,0,0,.53,.049,.31);
    for (const s of [-1,1]) box(book,ivory,.127*s,.038,0,.235,.045,.28).rotation.z = .075*s;
    book.position.set(0,1.09,.405);
    book.rotation.x = .39;
    actor.group.add(book);
    const caption = document.createElement('section');
    caption.className = 'dollhouse';
    const heading = document.createElement('strong');
    const label = document.createElement('small');
    const status = document.createElement('span');
    label.textContent = home.name + '  /  APT. ' + (unit + 1) + '  /  ' + plan.bedrooms + ' BEDROOM' + (plan.bedrooms === 2 ? 'S' : '');
    heading.textContent = data.name;
    caption.append(label,heading,status);
    state.container.append(caption);

    let w, h, last;
    function draw() {
        const width = state.container.clientWidth, height = state.container.clientHeight;
        if (width !== w || height !== h) {
            w = width;
            h = height;
            const ratio = width/height;
            const span = Math.max((plan.width+3.65)/ratio, (plan.depth+2.2)*height/Math.max(height-145, height*.61));
            camera.left = -(camera.right = span*ratio/2);
            camera.bottom = -(camera.top = span/2);
            camera.updateProjectionMatrix();
        }
        const snapshot = state.snapshot, resident = snapshot.neighbors[id], room = snapshot.apartments[id];
        const homeNow = resident.active && room.occupied && resident.interaction?.kind !== 'balcony';
        const action = !resident.active ? 'Away' : !room.occupied ? 'Out in town' :
            !homeNow ? 'On the balcony' : room.sleeping ? 'Asleep' :
            ['Reading by the window','Listening to the radio','Relaxing at home'][id%3];
        if (last !== action) { status.textContent = last = action; }
        actor.group.visible = homeNow;
        const dark = snapshot.time < 6 || snapshot.time >= 20;
        daylight.intensity = dark ? 1.04 : 1.94;
        daylight.color.set(dark ? '#afcbe7' : '#fffae8');
        sun.intensity = dark ? .87 : 2.28;
        lamp.intensity = room.lit ? (dark ? 13 : 2.4) : 0;
        if (homeNow) {
            const sleeping = room.sleeping;
            actor.group.position.set(sleeping ? layout.bedX : layout.sofaX, 0, sleeping ? layout.bedZ : .82);
            actor.group.rotation.set(0,0,0);
            const reading = !sleeping && id%3 === 0;
            book.visible = reading;
            actor.displayPhase = state.life.elapsed + id;
            actor.interaction = { id: 'room/flat', kind: sleeping ? 'asleep' : reading ? 'reading' : 'sitting',
                bed: {top: .745}, seat: .57, progress: 0 };
            actor.startInteraction = 0;
            animateActivity(state.world, actor, 1);
            if (!sleeping && id%3 === 1) actor.head.rotation.y = -.58*layout.mirror;
        }
        state.renderer.shadowMap.needsUpdate = true;
        state.renderer.render(scene, camera);
    }
    return { id, plan, scene, actor, draw, camera, controls, dispose() {
        caption.remove();
        controls.removeEventListener('change',wake);
        controls.dispose();
        // Restore touch handling on the shared canvas after disconnecting OrbitControls.
        state.renderer.domElement.style.touchAction = 'none';
        state.controls.enabled = true;
        layout.dispose();
        sun.shadow.dispose();
        state.renderer.shadowMap.needsUpdate = true;
    } };
}
