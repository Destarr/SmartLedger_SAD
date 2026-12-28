<template>
  <svg class="land" viewBox="0 0 540 400" aria-hidden="true">
    <circle cx="354" cy="139" r="92" fill="#f4db91"/>
    <path fill="#72b79b" d="M0 104Q108 85 255 193T540 160V400H0Z"/>
    <path fill="#a6d7aa" d="M0 260Q123 322 277 202T540 91V400H0Z"/>
    <path fill="#31866b" d="M0 158Q109 147 252 266T540 267V400H0Z"/>
    <path fill="#175947" d="M0 355Q147 406 321 253T540 198V400H0Z"/>
    <path v-for="n in 12" :key="n" :transform="'translate(0 '+n*9+')'" d="M0 221Q110 203 232 294T540 260" stroke="#c6eda2" opacity=".52" fill="none"/>
  </svg>
</template>
