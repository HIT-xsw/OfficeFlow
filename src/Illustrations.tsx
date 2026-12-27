const hue = {
  notice:['#126950','#1B9977','#61c6a6','#bfe7d9','#e5f5eb'],
  archive:['#b95a17','#e99438','#ffc46a','#ffdfac','#fff3db'],
  monthly:['#3156a2','#557eda','#8bb4f9','#c7dbff','#e6eeff']
}
export function Illustration({scene}:{scene:keyof typeof hue}){
 const [deep,ink,light,faint,bg]=hue[scene]
 return <svg viewBox="0 0 154 146" className="scene-art" aria-hidden="true">
   <defs>
    <linearGradient id={'p'+scene} x1="0" y1="0" x2=".85" y2="1">
     <stop stopColor={light}/><stop offset="1" stopColor={ink}/>
    </linearGradient>
    <linearGradient id={'w'+scene} x1=".2" y1="0" x2=".65" y2="1">
     <stop stopColor="#fff"/><stop offset="1" stopColor={bg}/>
    </linearGradient>
   </defs>
   <ellipse cx="86" cy="128" rx="54" ry="6" fill={deep} opacity=".085"/>
   <g fill={light}><path d="m27 36 2 6 6 2-6 2-2 6-2-6-6-2 6-2Z"/><circle cx="127" cy="75" r="2.5"/><circle cx="44" cy="21" r="2.5"/></g>
   {scene==='notice'?<g transform="rotate(-9 83 82)">
    <path d="M29 68 79 28l52 40v46q0 8-8 8H37q-8 0-8-8Z" fill={ink}/>
    <path d="M42 36q0-5 5-5h64q5 0 5 5v70H42Z" fill="#fff"/>
    <path d="M54 45h28v5H54Z" fill={ink}/>
    <path stroke={faint} strokeWidth="4" strokeLinecap="round" d="M55 60h48M55 70h40M55 80h25"/>
    <path d="m29 68 54 32 48-32v45q0 9-8 9H36q-7-1-7-9Z" fill={light}/>
    <path d="m129 69-49 31 50 17Z" fill={ink} opacity=".44"/>
    <path d="m30 118 45-30q5-4 10 0l45 30q-1 5-8 5H37q-6 0-7-5Z" fill="url(#pnotice)"/>
    <circle cx="80" cy="95" r="11" fill="#ffdf89"/><circle cx="80" cy="95" r="7.5" fill="#ffbc56"/>
    <path d="m101 29 41-12-19 30-6-11Z" fill={deep}/><path d="m117 36 25-19-17 23Z" fill={light}/><path d="M117 36v10l5-7Z" fill={ink}/>
   </g>:scene==='archive'?<g transform="rotate(5 82 75)">
    <path d="M28 47q0-7 7-7h24l11 10h52q7 0 7 7v58H28Z" fill={ink}/>
    <g transform="rotate(-16 76 77)"><rect x="50" y="31" width="64" height="73" rx="4" fill={faint}/></g>
    <g transform="rotate(4 92 76)">
     <rect x="53" y="25" width="69" height="81" rx="5" fill="#fff"/>
     <circle cx="68" cy="43" r="6" fill={light}/>
     <path d="M59 57q8-14 18 0Z" fill={ink}/>
     <path d="M84 41h25M84 51h18M64 67h45" stroke={faint} strokeWidth="4" strokeLinecap="round"/>
     <path d="M115 26v22q-2 10-9 1V31q2-13 12-8 5 2 5 10v16" fill="none" stroke={deep} strokeWidth="2.6" strokeLinecap="round"/>
    </g>
    <path d="M24 73h109l-6 43q-1 7-8 7H38q-7 0-8-7Z" fill="url(#parchive)"/>
    <path d="M21 71q0-3 5-3h105q5 0 5 3v9H21Z" fill="#ffcd85"/>
    <rect x="55" y="88" width="47" height="20" rx="4" fill="#fff4df"/>
    <path d="M67 98h23" stroke={ink} strokeWidth="4" strokeLinecap="round"/>
   </g>:<g transform="rotate(-8 86 77)">
    <rect x="49" y="37" width="78" height="91" rx="6" fill={ink} transform="rotate(15 90 90)"/>
    <rect x="36" y="23" width="82" height="100" rx="6" fill="url(#wmonthly)" stroke={faint}/>
    <rect x="46" y="35" width="34" height="5" rx="2" fill={ink}/>
    <path d="M47 49h49M47 106h60M47 96h60" stroke={faint} strokeWidth="3.5" strokeLinecap="round"/>
    <path d="M46 85V71h10v14Zm16 0V58h10v27Zm16 0V65h10v20Zm16 0V53h10v32Z" fill="url(#pmonthly)"/>
    <circle cx="112" cy="99" r="25" fill={deep}/>
    <path d="M112 99V73a26 26 0 0 1 26 26Z" fill={light}/><path d="m112 99 26 .1a26 26 0 0 1-12 21Z" fill="#a4e0c6"/>
    <circle cx="112" cy="99" r="11" fill="#f5f8ff"/>
   </g>}
 </svg>
}
