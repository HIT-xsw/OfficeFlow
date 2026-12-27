const {contextBridge,ipcRenderer}=require('electron')
const invoke=async(channel,...args)=>{
  const result=await ipcRenderer.invoke(channel,...args)
  if(!result.ok)throw Error(result.error)
  return result.value
}
contextBridge.exposeInMainWorld('office',{
  control:cmd=>invoke('control',cmd),
  progress:callback=>{const listener=(_event,info)=>callback(info);ipcRenderer.on('progress',listener);return ()=>ipcRenderer.removeListener('progress',listener)},
  select:(kind,extensions,multi)=>invoke('select',kind,extensions,multi),
  task:request=>invoke('task',request),
  show:path=>invoke('show',path),
  info:()=>invoke('info')
})
