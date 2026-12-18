import { Problem } from '../../core/errors/problem';

/** The title of a problem, followed by what the server says is wrong, if it says. */
export function problemMessage(problem: Problem): string {
  if (problem.code === 'validation_failed' && problem.details) {
    return Object.values(problem.details as Record<string, string[]>).flat().join(' ');
  }
  const details = problem.details as
    | { rows?: { section: string; row: string }[]; events?: { title: string }[]; state?: string; seats?: { section: string; row: string; number: number }[]; remaining?: number }
    | undefined;
  if (details?.seats?.length) {
    return `${problem.title}: ${details.seats.map((s) => `${s.section}/${s.row}/${s.number}`).join(', ')}.`;
  }
  if (details?.remaining !== undefined) {
    return `${problem.title}. You can reserve ${details.remaining} more.`;
  }
  if (details?.rows?.length) {
    return `${problem.title}. Missing: ${details.rows.map((r) => `${r.section}/${r.row}`).join(', ')}.`;
  }
  if (details?.events?.length) {
    return `${problem.title}: ${details.events.map((e) => e.title).join(', ')}.`;
  }
  return details?.state ? `${problem.title} (${details.state}).` : problem.title;
}

/** From a datetime-local input, which is in the user's own time zone, to the API's format. */
export const toIso = (local: string): string => new Date(local).toISOString();

/** From the API's format to the value of a datetime-local input. */
export function toLocalInput(iso: string | null): string {
  if (!iso) {
    return '';
  }
  const date = new Date(iso);
  return new Date(date.getTime() - date.getTimezoneOffset() * 60_000).toISOString().slice(0, 16);
}

const covers = [
  ['#5b21b6', '#db2777'],
  ['#0e7490', '#2563eb'],
  ['#b45309', '#dc2626'],
  ['#047857', '#0e7490'],
  ['#be185d', '#7c3aed'],
  ['#1d4ed8', '#7c3aed'],
];

/** A stable gradient for a category, so the same category always looks the same. */
export function coverStyle(category: string): string {
  let h = 0;
  for (const c of category) h = (h * 31 + c.charCodeAt(0)) >>> 0;
  const [a, b] = covers[h % covers.length];
  return `linear-gradient(135deg, ${a}, ${b})`;
}
