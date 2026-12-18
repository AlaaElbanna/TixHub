import { Routes } from '@angular/router';
import { roleGuard, signedInGuard, signedOutGuard } from './core/auth/auth.guards';
import { Roles } from './core/auth/user';

export const routes: Routes = [
  { path: '', loadComponent: () => import('./features/catalog/event-list/event-list').then((m) => m.EventList) },
  { path: 'events/:eventId', loadComponent: () => import('./features/catalog/event-page/event-page').then((m) => m.EventPage) },
  {
    path: 'organizer',
    canActivate: [roleGuard(Roles.Organizer)],
    children: [
      { path: 'venues', loadComponent: () => import('./features/catalog/venues/venues').then((m) => m.Venues) },
      { path: 'venues/:venueId', loadComponent: () => import('./features/catalog/venue-layout/venue-layout').then((m) => m.VenueLayout) },
      { path: 'events', loadComponent: () => import('./features/catalog/my-events/my-events').then((m) => m.MyEvents) },
      { path: 'events/:eventId', loadComponent: () => import('./features/catalog/manage-event/manage-event').then((m) => m.ManageEvent) },
      { path: 'events/:eventId/cancellation', loadComponent: () => import('./features/ticketing/event-cancellation/event-cancellation').then((m) => m.EventCancellation) },
      { path: 'events/:eventId/sales', loadComponent: () => import('./features/reporting/sales-dashboard').then((m) => m.SalesDashboard) },
      { path: 'events/:eventId/attendance', loadComponent: () => import('./features/checkin/attendance').then((m) => m.AttendancePage) },
    ],
  },
  {
    path: 'gate',
    canActivate: [roleGuard(Roles.GateStaff)],
    children: [
      { path: '', loadComponent: () => import('./features/checkin/gate-events').then((m) => m.GateEvents) },
      { path: ':eventId', loadComponent: () => import('./features/checkin/gate-scan').then((m) => m.GateScan) },
    ],
  },
  { path: 'orders', canActivate: [signedInGuard], loadComponent: () => import('./features/ticketing/my-orders/my-orders').then((m) => m.MyOrders) },
  { path: 'orders/:orderId', canActivate: [signedInGuard], loadComponent: () => import('./features/ticketing/order-page/order-page').then((m) => m.OrderPage) },
  { path: 'tickets', canActivate: [signedInGuard], loadComponent: () => import('./features/ticketing/my-tickets/my-tickets').then((m) => m.MyTickets) },
  { path: 'account', canActivate: [signedInGuard], loadComponent: () => import('./features/identity/home/home').then((m) => m.Home) },
  { path: 'login', canActivate: [signedOutGuard], loadComponent: () => import('./features/identity/login/login').then((m) => m.Login) },
  { path: 'register', canActivate: [signedOutGuard], loadComponent: () => import('./features/identity/register/register').then((m) => m.Register) },
  {
    path: 'admin/users',
    canActivate: [roleGuard(Roles.Administrator)],
    loadComponent: () => import('./features/identity/admin-users/admin-users').then((m) => m.AdminUsers),
  },
  { path: '**', redirectTo: '' },
];
