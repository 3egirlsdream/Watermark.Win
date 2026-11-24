window.watermarkLiveReference={
 async capture(name){
  await document.fonts.ready;await new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)));
  const selectors=['.m-dialog__content','.m-dialog','.m-overlay','.m-overlay__scrim','.new-template-dialog','.m-text-field','.m-text-field input','.m-text-field fieldset','.m-text-field legend','.m-text-field label','.m-text-field .m-messages','.m-text-field .m-messages__message','.m-text-field .m-text-field__details','.primary-action'];
  const measure=e=>{const r=e.getBoundingClientRect(),s=getComputedStyle(e);return{text:e.textContent.trim(),value:e.value,focused:document.activeElement===e,disabled:e.disabled,classes:e.className,rect:{x:r.x,y:r.y,width:r.width,height:r.height},color:s.color,background:s.backgroundColor,boxShadow:s.boxShadow,zIndex:s.zIndex,fontFamily:s.fontFamily,fontSize:s.fontSize,fontWeight:s.fontWeight,lineHeight:s.lineHeight,transform:s.transform,border:s.border,borderColor:s.borderColor,borderWidth:s.borderWidth,opacity:s.opacity,display:s.display,padding:s.padding,margin:s.margin,scrollHeight:e.scrollHeight,clientHeight:e.clientHeight,overflowY:s.overflowY};};
  const prefix=new URLSearchParams(location.search).get('case');name=prefix?prefix+'-'+name:name;
  const field=document.querySelector('.m-text-field');let raster=null;
  if(field){
   const clone=field.cloneNode(true),originals=[field,...field.querySelectorAll('*')],copies=[clone,...clone.querySelectorAll('*')];
   originals.forEach((original,i)=>{const computed=getComputedStyle(original);for(const property of computed)copies[i].style.setProperty(property,computed.getPropertyValue(property),'important');copies[i].style.setProperty('animation','none','important');copies[i].style.setProperty('transition','none','important');if(original instanceof HTMLInputElement)copies[i].setAttribute('value',original.value);});
   clone.style.setProperty('margin','0','important');const rect=field.getBoundingClientRect();
   const svg=`<svg xmlns="http://www.w3.org/2000/svg" width="${rect.width}" height="${rect.height+20}"><foreignObject x="0" y="0" width="${rect.width}" height="${rect.height+20}"><div xmlns="http://www.w3.org/1999/xhtml" style="padding-top:10px">${new XMLSerializer().serializeToString(clone)}</div></foreignObject></svg>`;
   const source=new Image();source.src='data:image/svg+xml;charset=utf-8,'+encodeURIComponent(svg);await source.decode();const canvas=document.createElement('canvas');canvas.width=rect.width*2;canvas.height=(rect.height+20)*2;const context=canvas.getContext('2d');context.fillStyle='white';context.fillRect(0,0,canvas.width,canvas.height);context.scale(2,2);context.drawImage(source,0,0);raster={scale:2,paddingTop:10,kind:'Browser raster of cloned original DOM with every computed style inlined; not a full-window screenshot.',png:canvas.toDataURL('image/png').split(',')[1]};
  }
  await fetch('/measure/'+name,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({name,raster,viewport:{width:innerWidth,height:innerHeight},elements:Object.fromEntries(selectors.map(s=>[s,[...document.querySelectorAll(s)].filter(e=>e.getClientRects().length&&getComputedStyle(e).display!=='none').map(measure)]))})});
 },
 async start(){
  const wait=()=>new Promise(resolve=>setTimeout(resolve,900));await wait();await this.capture('initial');
  if(new URLSearchParams(location.search).has('quick')){parent.postMessage({type:'wm-live-measured'},location.origin);return;}
  const input=document.querySelector('.m-text-field input');input.focus();await wait();await this.capture('filled-focus');
  input.value='';input.dispatchEvent(new Event('input',{bubbles:true}));input.dispatchEvent(new Event('change',{bubbles:true}));await wait();await this.capture('empty-focus');
  input.blur();await wait();await this.capture('empty-blur');
  input.focus();input.value='   ';input.dispatchEvent(new Event('input',{bubbles:true}));input.dispatchEvent(new Event('change',{bubbles:true}));await wait();await this.capture('space-focus');
  input.blur();await wait();await this.capture('space-blur');
  input.focus();input.value='测试模板';input.dispatchEvent(new Event('input',{bubbles:true}));input.dispatchEvent(new Event('change',{bubbles:true}));await wait();await this.capture('refilled-focus');
  input.blur();await wait();await this.capture('refilled-blur');document.title='轻影原版交互参照 · 已完成';
 }
};
window.addEventListener('keydown',e=>{if(e.key==='Escape')setTimeout(()=>watermarkLiveReference.capture('escape'),1200);});
