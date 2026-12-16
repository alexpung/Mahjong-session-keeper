D="#4a2a02"
def head_inner():
    return f'''
<g filter="url(#sculpt)">
 <!-- mane: jagged flames sweeping back -->
 <path d="M-6,-44 C-40,-96 -96,-96 -150,-140 C-116,-96 -98,-80 -76,-62 C-120,-78 -160,-62 -192,-80 C-152,-44 -118,-36 -86,-30 C-130,-20 -158,8 -190,12 C-148,24 -112,14 -82,4 C-118,26 -130,58 -156,76 C-110,70 -78,48 -54,30 C-66,56 -70,86 -88,110 C-46,90 -24,64 -8,42 C-26,10 -34,-12 -6,-44Z" fill="url(#gl)" stroke="{D}" stroke-width="2.4" stroke-linejoin="round"/>
 <!-- horns: long, ridged, swept back -->
 <path d="M22,-50 C-6,-92 -58,-126 -132,-150 C-118,-138 -60,-110 -24,-74 C-40,-112 -52,-138 -46,-176 C-28,-140 -6,-104 18,-80 C30,-68 38,-60 42,-52Z" fill="url(#gl)" stroke="{D}" stroke-width="2.4" stroke-linejoin="round"/>
 <path d="M50,-56 C46,-96 24,-132 -10,-168 C30,-140 60,-110 74,-70Z" fill="url(#gl)" stroke="{D}" stroke-width="2.4" stroke-linejoin="round"/>
 <!-- lower jaw, dropped wide open -->
 <path d="M8,22 C40,30 80,40 116,52 C136,58 152,58 166,48 C172,60 164,74 146,76 C110,80 60,70 24,56 Z" fill="url(#gb)" stroke="{D}" stroke-width="2.6" stroke-linejoin="round"/>
 <!-- cheek frills: sharp fins pointing back -->
 <path d="M30,10 L-30,-6 L10,18 L-36,28 L16,32 L-20,56 L36,40Z" fill="url(#gl)" stroke="{D}" stroke-width="2.2" stroke-linejoin="round"/>
 <!-- beard: pointed strands -->
 <path d="M44,60 C40,86 24,104 6,128 C36,110 54,96 64,70 C66,96 58,116 52,140 C74,116 84,96 86,74 C94,94 96,110 96,130 C108,104 108,88 104,74 Z" fill="url(#gl)" stroke="{D}" stroke-width="2.2" stroke-linejoin="round"/>
</g>
 <!-- the mouth's inside -->
 <path d="M64,16 C90,14 130,8 160,4 C162,18 160,34 160,44 C130,52 100,44 64,28 Z" fill="#4a0e06"/>
 <path d="M70,24 C100,30 130,34 156,30 C170,28 178,36 172,44 C160,42 140,44 120,44 C100,42 84,36 70,30Z" fill="#a8321a" stroke="#3a0a04" stroke-width="1.4"/>
<g filter="url(#sculpt)">
 <!-- skull and snout: low, flat brow, snout wrinkled in a snarl -->
 <path d="M-12,-36 C14,-58 44,-66 70,-58 C92,-52 108,-40 130,-34 C146,-32 156,-44 170,-38 C186,-30 188,-10 176,-2 C168,8 156,8 150,2 C140,6 128,8 116,10 C96,12 80,14 64,18 C44,26 24,30 8,30 C-2,30 -10,24 -14,18 Z" fill="url(#gb)" stroke="{D}" stroke-width="2.8" stroke-linejoin="round"/>
 <!-- heavy brow ridge, slanting down over the eye -->
 <path d="M24,-58 C40,-80 70,-82 86,-70 C98,-60 110,-50 124,-40 C108,-40 96,-42 86,-46 C76,-40 60,-40 46,-44 C38,-48 30,-52 24,-58Z" fill="url(#gl)" stroke="{D}" stroke-width="2.4" stroke-linejoin="round"/>
 <path d="M30,-62 L18,-96 L44,-70 L46,-108 L62,-74 L78,-104 L80,-70Z" fill="url(#gl)" stroke="{D}" stroke-width="2.2" stroke-linejoin="round"/>
 <!-- flared nose -->
 <path d="M158,-40 C176,-54 198,-42 194,-22 C190,-8 174,-6 168,-16 C164,-26 170,-32 176,-28" fill="url(#gl)" stroke="{D}" stroke-width="2.4"/>
</g>
 <ellipse cx="182" cy="-24" rx="4.5" ry="3" fill="#2a1200" transform="rotate(-20 182 -24)"/>
 <!-- snarl wrinkles -->
 <path d="M112,-30 c6,-8 14,-10 20,-6 M120,-22 c6,-8 16,-10 22,-6 M128,-14 c6,-7 14,-8 20,-4 M100,-24 c4,-6 10,-8 14,-6" fill="none" stroke="{D}" stroke-width="2.2" stroke-linecap="round"/>
 <!-- cheek muscle -->
 <path d="M24,-10 C40,-20 60,-14 66,2" fill="none" stroke="{D}" stroke-width="2.2" stroke-linecap="round"/>
 <path d="M30,4 C44,-2 56,2 60,12" fill="none" stroke="{D}" stroke-width="1.8" stroke-linecap="round"/>
 <!-- scowl: the brow's edge pressing down on the eye -->
 <path d="M50,-58 C70,-58 92,-52 112,-38 C96,-44 78,-48 58,-48Z" fill="{D}"/>
 <!-- eye: narrow, angled, glowing, slit pupil -->
 <path d="M56,-44 C68,-52 90,-50 104,-38 C90,-32 70,-32 56,-44Z" fill="url(#eye)" stroke="{D}" stroke-width="2.2" filter="url(#glow)"/>
 <path d="M80,-50 C78,-44 78,-40 80,-35 C82,-40 82,-44 80,-50Z" fill="#1a0600"/>
 <circle cx="76" cy="-45" r="1.6" fill="#fff"/>
 <!-- teeth: small rows -->
 <path d="M70,18 l3,7 l4,-7 l3,7 l4,-8 l3,7 l4,-8 l3,7 l4,-8 l3,7 l4,-8 l3,7 l4,-8 l3,7 l4,-8" fill="#fff6d8" stroke="{D}" stroke-width="1.2" stroke-linejoin="round"/>
 <path d="M80,48 l4,-7 l3,8 l4,-7 l3,8 l4,-7 l3,8 l4,-7 l3,8 l4,-7 l3,8" fill="#fff6d8" stroke="{D}" stroke-width="1.2" stroke-linejoin="round"/>
 <!-- fangs -->
 <path d="M146,4 C148,18 146,32 140,44 C138,30 136,16 136,6Z" fill="#fff8e0" stroke="{D}" stroke-width="1.6"/>
 <path d="M100,12 C102,22 100,32 96,40 C94,30 92,20 92,13Z" fill="#fff8e0" stroke="{D}" stroke-width="1.5"/>
 <path d="M152,52 C154,40 156,28 160,20 C162,32 162,44 160,54Z" fill="#fff8e0" stroke="{D}" stroke-width="1.5"/>
 <path d="M112,48 C112,40 114,32 118,26 C120,34 120,42 118,50Z" fill="#fff8e0" stroke="{D}" stroke-width="1.4"/>
 <!-- whiskers -->
 <path d="M178,-36 C214,-76 262,-70 278,-44 C290,-24 276,-4 258,-12" fill="none" stroke="{D}" stroke-width="5" stroke-linecap="round"/>
 <path d="M178,-36 C214,-76 262,-70 278,-44 C290,-24 276,-4 258,-12" fill="none" stroke="#f4c84a" stroke-width="2.6" stroke-linecap="round"/>
 <path d="M170,0 C200,24 196,70 226,92 C246,106 268,94 262,76" fill="none" stroke="{D}" stroke-width="5" stroke-linecap="round"/>
 <path d="M170,0 C200,24 196,70 226,92 C246,106 268,94 262,76" fill="none" stroke="#f4c84a" stroke-width="2.6" stroke-linecap="round"/>
'''
EXTRA_DEFS='''<radialGradient id="eye" cx=".45" cy=".5" r=".6"><stop offset="0" stop-color="#fff3a0"/><stop offset=".45" stop-color="#ffb21a"/><stop offset="1" stop-color="#c2280c"/></radialGradient>
<filter id="glow" x="-50%" y="-100%" width="200%" height="300%"><feGaussianBlur in="SourceGraphic" stdDeviation="2.5" result="g"/><feMerge><feMergeNode in="g"/><feMergeNode in="SourceGraphic"/></feMerge></filter>'''
