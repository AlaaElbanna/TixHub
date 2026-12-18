/** Time left until a moment, by the server's clock. Null once it has passed. */
export function timeLeft(until: string, now: number, clockOffset: number): string | null {
  const seconds = Math.ceil((Date.parse(until) - now - clockOffset) / 1000);
  if (seconds <= 0) {
    return null;
  }
  const minutes = Math.floor(seconds / 60);
  return `${minutes}:${String(seconds % 60).padStart(2, '0')}`;
}
