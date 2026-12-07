import {
  HubConnectionBuilder,
  type HubConnection,
} from "@microsoft/signalr";
import { getAccessToken } from "./authToken";
import { refreshAccessToken } from "./http";

export type BookingChangedNotification = {
  bookingId: string;
  status: string;
};

function buildBookingHubConnection(): HubConnection {
  return new HubConnectionBuilder()
    .withUrl("/hubs/bookings", {
      accessTokenFactory: async () => {
        await refreshAccessToken();
        return getAccessToken() ?? "";
      },
    })
    .withAutomaticReconnect()
    .build();
}

export const bookingHubConnection = buildBookingHubConnection();