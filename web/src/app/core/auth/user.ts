/** The signed-in user, read from the claims inside the access token. */
export interface User {
  id: string;
  email: string;
  name: string;
  roles: string[];
}

/** Role names. They match TixHub.Identity.Contracts.Roles on the server. */
export const Roles = {
  Customer: 'Customer',
  Organizer: 'Organizer',
  GateStaff: 'GateStaff',
  Administrator: 'Administrator',
} as const;

/**
 * Reads the claims of an access token. It does not check the signature: the server does that
 * on every request. The client only needs the claims to decide what to show.
 */
export function userFromToken(accessToken: string): User {
  const base64 = accessToken.split('.')[1].replace(/-/g, '+').replace(/_/g, '/');
  const bytes = Uint8Array.from(atob(base64), (c) => c.charCodeAt(0));
  const claims = JSON.parse(new TextDecoder().decode(bytes));
  const role = claims.role ?? [];
  return {
    id: claims.sub,
    email: claims.email,
    name: claims.name,
    roles: Array.isArray(role) ? role : [role],
  };
}
