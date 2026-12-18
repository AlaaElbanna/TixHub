import { describe, expect, it } from 'vitest';
import { RepeatGuard, decodeQr } from './qr-reader';

// A QR code of "ghFWZEuGoHXpdTQBLqaHhQ" made by the QR library the server uses, with its quiet zone.
const MODULES = `
000000000000000000000000000000000
000000000000000000000000000000000
000000000000000000000000000000000
000000000000000000000000000000000
000011111110000000101011111110000
000010000010001000010010000010000
000010111010100110111010111010000
000010111010101001100010111010000
000010111010100010011010111010000
000010000010110110010010000010000
000011111110101010101011111110000
000000000000100010100000000000000
000010111110011110110011111000000
000000011000111101011011000010000
000011110011101000011001111110000
000011111101101110010011100010000
000010000010011101111110100000000
000011001100001011011111000000000
000010101110010000010001101110000
000010110001110010011011000100000
000010100011011010111111100110000
000000000000100000101000111000000
000011111110001110011010111110000
000010000010100100101000100000000
000010111010110100011111110110000
000010111010101011010110000110000
000010111010111001100101000010000
000010000010001011011011000010000
000011111110100010100011001110000
000000000000000000000000000000000
000000000000000000000000000000000
000000000000000000000000000000000
000000000000000000000000000000000
`.trim().split('\n');

/** Camera-like pixels (RGBA) of the code, each module drawn as a square of `scale` pixels. */
function pixels(scale: number): { data: Uint8ClampedArray; size: number } {
  const size = MODULES.length * scale;
  const data = new Uint8ClampedArray(size * size * 4);
  for (let y = 0; y < size; y++) {
    for (let x = 0; x < size; x++) {
      const dark = MODULES[Math.floor(y / scale)][Math.floor(x / scale)] === '1';
      const i = (y * size + x) * 4;
      data[i] = data[i + 1] = data[i + 2] = dark ? 0 : 255;
      data[i + 3] = 255;
    }
  }
  return { data, size };
}

describe('decodeQr', () => {
  it('reads the ticket code from pixels', async () => {
    const { data, size } = pixels(6);
    expect(await decodeQr(data, size, size)).toBe('ghFWZEuGoHXpdTQBLqaHhQ');
  });

  it('answers null when there is no code in view', async () => {
    const blank = new Uint8ClampedArray(200 * 200 * 4).fill(255);
    expect(await decodeQr(blank, 200, 200)).toBeNull();
  });
});

describe('RepeatGuard', () => {
  it('sends a code once while it stays in view', () => {
    const guard = new RepeatGuard(1500);
    expect(guard.accept('A', 0)).toBe(true);
    for (let t = 100; t <= 10000; t += 100) {
      expect(guard.accept('A', t)).toBe(false);
    }
  });

  it('sends it again after it was out of view, and a different code at once', () => {
    const guard = new RepeatGuard(1500);
    expect(guard.accept('A', 0)).toBe(true);
    expect(guard.accept('B', 200)).toBe(true);
    expect(guard.accept('A', 400)).toBe(true);
    expect(guard.accept('A', 2200)).toBe(true);
    expect(guard.accept('A', 2300)).toBe(false);
  });
});
