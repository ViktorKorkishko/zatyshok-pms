/** Role codes of the API (identity.Roles); the guest has no access to the staff workplace. */
export const Roles = {
  Receptionist: 'Receptionist',
  ReservationAgent: 'ReservationAgent',
  Housekeeper: 'Housekeeper',
  HeadHousekeeper: 'HeadHousekeeper',
  HotelManager: 'HotelManager',
  Accountant: 'Accountant',
  Executive: 'Executive',
  Administrator: 'Administrator',
} as const

export type RoleCode = (typeof Roles)[keyof typeof Roles]

export const roleNames: Record<string, string> = {
  Guest: 'Гість',
  Receptionist: 'Оператор рецепції',
  ReservationAgent: 'Оператор відділу бронювання',
  Housekeeper: 'Покоївка',
  HeadHousekeeper: 'Старша покоївка',
  HotelManager: 'Менеджер готелю',
  Accountant: 'Бухгалтер',
  Executive: 'Керівництво мережі',
  Administrator: 'Адміністратор системи',
}

const { Receptionist, ReservationAgent, Housekeeper, HeadHousekeeper, HotelManager, Accountant, Executive, Administrator } =
  Roles

/**
 * Who may do what in the interface. The API checks every request itself (NFR-08); the interface only hides
 * what the role cannot do, with the same roles as the [AllowedRoles] of the endpoints.
 */
export const can = {
  useFrontDesk: [Receptionist, HotelManager],
  checkIn: [Receptionist],
  checkOut: [Receptionist, HotelManager],
  confirmDebt: [HotelManager],
  viewBookings: [Receptionist, ReservationAgent, HotelManager],
  editBookings: [Receptionist, ReservationAgent],
  manageGuests: [Receptionist, ReservationAgent, HotelManager],
  viewRooms: [Administrator, HotelManager, Receptionist, HeadHousekeeper, Housekeeper],
  addRoomNote: [HotelManager, Receptionist, HeadHousekeeper, Housekeeper],
  switchRoomService: [Administrator, HotelManager],
  manageRooms: [Administrator, HotelManager],
  doOwnTasks: [Housekeeper],
  manageTasks: [HeadHousekeeper, HotelManager],
  hurryCleaning: [Receptionist, HeadHousekeeper, HotelManager],
  viewIssues: [Housekeeper, HeadHousekeeper, HotelManager],
  reportIssues: [Housekeeper, HeadHousekeeper, HotelManager],
  resolveIssues: [HeadHousekeeper, HotelManager],
  viewInvoices: [Receptionist, HotelManager, Accountant],
  addServices: [Receptionist],
  takePayments: [Receptionist, Accountant],
  voidPayments: [Accountant],
  viewServices: [Administrator, Receptionist],
  viewOccupancy: [HotelManager, Executive, Accountant, ReservationAgent],
  viewRevenue: [HotelManager, Executive, Accountant],
  manageStaff: [Administrator],
  viewAudit: [Administrator, HotelManager],
} satisfies Record<string, readonly RoleCode[]>

export type Permission = keyof typeof can

export function allows(role: string | undefined, permission: Permission): boolean {
  return role !== undefined && (can[permission] as readonly string[]).includes(role)
}

export interface NavItem {
  to: string
  label: string
  permission: Permission
}

/** The menu; each role sees its items in this order, the first one is its start page. */
export const navItems: NavItem[] = [
  { to: '/front-desk', label: 'Рецепція', permission: 'useFrontDesk' },
  { to: '/my-tasks', label: 'Мої завдання', permission: 'doOwnTasks' },
  { to: '/bookings', label: 'Бронювання', permission: 'viewBookings' },
  { to: '/guests', label: 'Гості', permission: 'manageGuests' },
  { to: '/housekeeping', label: 'Прибирання', permission: 'manageTasks' },
  // Before «Номери»: the administrator starts with the users (UC-02, step 2).
  { to: '/staff', label: 'Персонал', permission: 'manageStaff' },
  { to: '/rooms', label: 'Номери', permission: 'viewRooms' },
  { to: '/maintenance', label: 'Несправності', permission: 'viewIssues' },
  { to: '/invoices', label: 'Рахунки', permission: 'viewInvoices' },
  { to: '/reports', label: 'Звіти', permission: 'viewOccupancy' },
  { to: '/audit', label: 'Журнал аудиту', permission: 'viewAudit' },
]

export function menuFor(role: string): NavItem[] {
  return navItems.filter((item) => allows(role, item.permission))
}

/** The start page of a role. */
export function homeFor(role: string): string {
  return menuFor(role)[0]?.to ?? '/no-access'
}
