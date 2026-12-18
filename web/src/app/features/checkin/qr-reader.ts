/**
 * Decides which camera reads are sent to the server. The camera reads the same ticket many times a second,
 * and every request is recorded as a scan attempt, so a code is sent once while it stays in view.
 * It may be sent again only after it was out of view for `gapMs` (the next person holding the same ticket up).
 */
export class RepeatGuard {
  private last = '';
  private lastSeenAt = 0;

  constructor(private readonly gapMs = 1500) {}

  /** True when the code should be sent now. Call it for every read. */
  accept(code: string, now: number): boolean {
    const send = code !== this.last || now - this.lastSeenAt > this.gapMs;
    this.last = code;
    this.lastSeenAt = now;
    return send;
  }
}

/** Reads a QR code from camera pixels (RGBA). The decoder is loaded the first time it is needed. */
export async function decodeQr(pixels: Uint8ClampedArray, width: number, height: number): Promise<string | null> {
  const { default: jsQR } = await import('jsqr');
  return jsQR(pixels, width, height, { inversionAttempts: 'dontInvert' })?.data ?? null;
}
