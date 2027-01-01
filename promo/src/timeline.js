// Single source of truth for timing. Picture and sound both read this.
export const FPS = 60, END = 29.4, BEAT = 0.6;

const human = [0, .008, -.006, .01, -.004, .006, -.009, .004, .009, -.007, .003, .006, -.005, .008, 0, -.006, .007, -.003];
const roll = (keys, start, step) => keys.map((k, i) => ({ key: k, t: +(start + i * step + human[i % human.length] * step / .15).toFixed(4) }));

// Every before/after pair below is real output of Hafuch's engine (see verify.swift).
export const LINES = {
  mom:  { typed: 'tnt tbh cvrhui', fixed: 'אמא אני בהריון', more: ', תאומים' },
  dev:  { keep: ['עשיתי', 'deploy', 'ועכשיו'], typed: 'קהקרטאיןמע ןד גם׳מ', fixed: 'everything is down' },
  reply: 'nzk yuc!!!',
};

export const T = {
  ding1: 0.6,
  type1: roll(['t','n','t',' ','t','b','h',' ','c','v','r','h','u','i'], 2.4, .13),
  reveal: 4.8,
  cap1: [5.6, 6.5], cap2: [6.58, 7.65],
  tapCap: [7.7, 9.3],
  tap1: [8.4, 8.7], wave1: 8.79,
  flip1: [9.5, 11.0],
  cap3: [11.45, 13.85],
  type2: roll(["'",' ',',','t','u','n','h','o'], 12.0, .135),
  send: 13.2,
  swipe1: [14.05, 14.65],
  type3: roll(['e','v','e','r','y','t','h','i','n','g',' ','i','s',' ','d','o','w','n'], 14.7, .078),
  cutIn: 16.25, tap2: [16.5, 16.8], wave2: 16.88, cutOut: 17.02,
  flip2: [17.1, 18.45],
  cap4: [18.75, 20.3],
  swipe2: [20.3, 20.85],
  dots: [20.9, 21.58], ding2: 21.6,
  cap5: [22.55, 24.15],
  cup: [23.85, 24.75], foam: [24.45, 25.75], tag: 25.5, sub: 26.3,
};
