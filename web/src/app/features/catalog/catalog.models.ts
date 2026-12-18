export interface EventFilter {
  city?: string;
  category?: string;
  from?: string;
  to?: string;
}

export interface EventSummary {
  id: string;
  title: string;
  category: string;
  city: string;
  venue: string;
  startsAt: string;
  state: string;
}

export interface EventPageResult {
  events: EventSummary[];
  page: number;
  pageSize: number;
  total: number;
}

export interface Price {
  id: string;
  name: string;
  currentPrice: number;
  price: number;
  earlyBirdPrice: number | null;
  earlyBirdEndsAt: string | null;
}

export interface EventDetails {
  id: string;
  title: string;
  description: string;
  category: string;
  venue: string;
  address: string;
  city: string;
  startsAt: string;
  endsAt: string;
  state: string;
  salesOpenAt: string;
  salesOpen: boolean;
  serverTime: string;
  currency: string;
  categories: Price[];
}

export interface SeatMap {
  eventId: string;
  sections: {
    name: string;
    rows: { name: string; categoryId: string | null; seats: { id: string; number: number; available: boolean }[] }[];
  }[];
}

export interface VenueInput {
  name: string;
  address: string;
  city: string;
  capacity: number;
}

export interface VenueSummary {
  id: string;
  name: string;
  city: string;
  capacity: number;
  seatCount: number;
}

export interface SectionLayout {
  name: string;
  rows: { name: string; seats: number }[];
}

export interface Venue {
  id: string;
  name: string;
  address: string;
  city: string;
  capacity: number;
  layoutVersion: number;
  sections: SectionLayout[];
}

export interface MyEventSummary {
  id: string;
  title: string;
  venueId: string;
  startsAt: string;
  state: string;
}

export interface EventDetailsInput {
  title: string;
  description: string;
  category: string;
  startsAt: string;
  endsAt: string;
}

export interface MyEvent extends EventDetailsInput {
  id: string;
  venueId: string;
  state: string;
  salesOpenAt: string | null;
  earlyBirdEndsAt: string | null;
  categories: {
    id: string;
    name: string;
    price: number;
    earlyBirdPrice: number | null;
    rows: { section: string; row: string }[];
  }[];
}

export interface TicketCategoriesInput {
  earlyBirdEndsAt: string | null;
  categories: { name: string; price: number; earlyBirdPrice: number | null; rows: { section: string; row: string }[] }[];
}

export interface GateStaffMember {
  userId: string;
  email: string;
  fullName: string;
}
