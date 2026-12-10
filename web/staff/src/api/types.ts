import type { components } from './schema'

/** Schemas of the API document; schema.d.ts is generated from it by `npm run api:types`. */
export type Schemas = components['schemas']

export type Session = Schemas['SessionResponse']
export type SignedInUser = Schemas['SignedInUserResponse']
export type Hotel = Schemas['HotelResponse']
export type RoomCategory = Schemas['RoomCategoryResponse']
export type Room = Schemas['RoomResponse']
export type RoomStatus = Schemas['RoomStatus']
export type RoomOption = Schemas['RoomOptionResponse']
export type Booking = Schemas['BookingResponse']
export type BookingSummary = Schemas['BookingSummaryResponse']
export type BookingStatus = Schemas['BookingStatus']
export type BookingSource = Schemas['BookingSource']
export type Availability = Schemas['AvailabilityResponse']
export type CategoryAvailability = Schemas['CategoryAvailabilityResponse']
export type Guest = Schemas['GuestResponse']
export type GuestRequest = Schemas['GuestRequest']
export type DocumentType = Schemas['DocumentType']
export type Stay = Schemas['StayResponse']
export type Dashboard = Schemas['FrontDeskDashboardResponse']
export type Invoice = Schemas['InvoiceResponse']
export type InvoiceStatus = Schemas['InvoiceStatus']
export type PaymentMethod = Schemas['PaymentMethod']
export type PaymentKind = Schemas['PaymentKind']
export type Service = Schemas['ServiceResponse']
export type HousekeepingTask = Schemas['HousekeepingTaskResponse']
export type HousekeepingTaskStatus = Schemas['HousekeepingTaskStatus']
export type HousekeepingTaskType = Schemas['HousekeepingTaskType']
export type Housekeeper = Schemas['HousekeeperResponse']
export type MaintenanceIssue = Schemas['MaintenanceIssueResponse']
export type OccupancyReport = Schemas['OccupancyReportResponse']
export type RevenueReport = Schemas['RevenueReportResponse']
export type ReportGrouping = Schemas['ReportGrouping']
export type StaffAccount = Schemas['StaffAccountResponse']
export type UserStatus = Schemas['UserStatus']
export type Role = Schemas['RoleResponse']
export type AuditEntry = Schemas['AuditLogResponse']
export type AuditAction = Schemas['AuditAction']

/** A page of a list: items and the paging of the API (PagedResponse). */
export interface Page<T> {
  items: T[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
}
