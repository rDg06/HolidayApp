// Passa para outra fotografia de uma publicação
export function goTo(strip, index) {
    const still = matchMedia('(prefers-reduced-motion: reduce)').matches;
    strip.scrollTo({ left: strip.clientWidth * index, behavior: still ? 'auto' : 'smooth' });
}
