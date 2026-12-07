import { useQueryClient } from "@tanstack/react-query";
import { type ReactNode, useEffect } from "react";
import { bookingHubConnection } from "../../lib/signalR";
import { useAuth } from "../auth/useAuth";

const BOOKING_CHANGED_EVENT = "BookingChanged";

export function RealtimeProvider({ children }: { children: ReactNode }) {
  const { status } = useAuth();
  const queryClient = useQueryClient();

  useEffect(() => {
    if (status !== "authenticated") {
      void bookingHubConnection.stop();
      return;
    }

    const onBookingChanged = () => {
      void queryClient.invalidateQueries({ queryKey: ["bookings"] });
      void queryClient.invalidateQueries({ queryKey: ["products"] });
    };

    bookingHubConnection.on(BOOKING_CHANGED_EVENT, onBookingChanged);

    if (bookingHubConnection.state === "Disconnected") {
      void bookingHubConnection.start().catch((error: unknown) => {
        console.error("Не удалось подключиться к SignalR", error);
      });
    }

    return () => {
      bookingHubConnection.off(BOOKING_CHANGED_EVENT, onBookingChanged);
      void bookingHubConnection.stop();
    };
  }, [status, queryClient]);

  return <>{children}</>;
}
