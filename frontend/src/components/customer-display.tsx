"use client";

/* eslint-disable @next/next/no-img-element -- Receives only a validated same-origin raster blob. */
import { useEffect, useState } from "react";
import {
  DisplayReceiver,
  displayFreshness,
  heartbeatMs,
  validCapability,
  type DisplayMessage,
  type DisplayView,
} from "@/lib/customer-display";

const messages: Record<DisplayView["state"], string> = {
  welcome: "Welcome",
  provisional: "Cart in progress",
  quoted: "Checkout total confirmed",
  processing: "Recording payment…",
  failed: "Checkout requires attention",
  uncertain: "Waiting for confirmation",
  completed: "Thank you",
};

export function CustomerDisplay() {
  const [view, setView] = useState<DisplayView | null>(null);
  const [connection, setConnection] = useState("connecting");
  useEffect(() => {
    if (
      typeof BroadcastChannel === "undefined" ||
      !globalThis.crypto?.randomUUID ||
      !window.opener
    ) {
      const timer = window.setTimeout(() => setConnection("unsupported"), 0);
      return () => window.clearTimeout(timer);
    }
    const opener = window.opener as Window;
    const receiver = crypto.randomUUID();
    let checkout: string | undefined;
    let channel: BroadcastChannel | undefined;
    let current: DisplayReceiver | undefined;
    let sequence = 0;
    let lastSeen = performance.now();
    let transaction = crypto.randomUUID();
    let revision = 0;
    function send(type: "ACK" | "SNAPSHOT_REQUEST") {
      if (!channel || !checkout) return;
      channel.postMessage({
        version: 1,
        checkout,
        receiver: checkout,
        sender: receiver,
        sequence: ++sequence,
        transaction,
        revision,
        type,
      } satisfies DisplayMessage);
    }
    function requestPairing() {
      if (!opener.closed)
        opener.postMessage("conex360-display-request-v1", location.origin);
    }
    function pair(event: MessageEvent) {
      if (
        channel ||
        event.origin !== location.origin ||
        event.source !== opener ||
        event.data?.type !== "conex360-display-pair-v1" ||
        !validCapability(event.data.capability) ||
        typeof event.data.checkout !== "string" ||
        !/^[\da-f-]{36}$/.test(event.data.checkout)
      )
        return;
      checkout = event.data.checkout as string;
      current = new DisplayReceiver(checkout, receiver, location.origin);
      channel = new BroadcastChannel(
        "conex360-display-v1:" + event.data.capability,
      );
      channel.onmessage = (update) => {
        const result = current?.accept(update.data);
        if (!result) return;
        lastSeen = performance.now();
        if (result === "clear") {
          setView(null);
          setConnection("connecting");
        } else {
          setConnection("connected");
          if (result !== "heartbeat") setView(result);
        }
        transaction = update.data.transaction as ReturnType<
          typeof crypto.randomUUID
        >;
        revision = update.data.revision as number;
        send("ACK");
      };
      send("SNAPSHOT_REQUEST");
    }
    window.addEventListener("message", pair);
    requestPairing();
    const timer = window.setInterval(() => {
      const state = displayFreshness(performance.now(), lastSeen);
      if (state === "disconnected") setView(null);
      if (state !== "connected") {
        setConnection(state);
        current?.resynchronize();
        send("SNAPSHOT_REQUEST");
      }
      if (!channel) requestPairing();
    }, heartbeatMs / 2);
    return () => {
      window.clearInterval(timer);
      window.removeEventListener("message", pair);
      channel?.close();
    };
  }, []);
  const [fullscreenError, setFullscreenError] = useState("");
  const status =
    connection === "connected"
      ? ""
      : connection === "stale"
        ? "Updates paused. Reconnecting…"
        : connection === "disconnected"
          ? "Disconnected. Waiting for the cashier…"
          : connection === "unsupported"
            ? "Open this screen from a supported cashier window."
            : "Connecting to the cashier…";
  return (
    <main className="customer-screen">
      <header>
        <div>
          {view?.logo && <img src={view.logo} alt="" />}
          <strong>{view?.business ?? "Conex360"}</strong>
        </div>
        <button
          onClick={async () => {
            try {
              if (document.fullscreenElement) await document.exitFullscreen();
              else await document.documentElement.requestFullscreen();
            } catch {
              setFullscreenError("Fullscreen is unavailable in this browser.");
            }
          }}
        >
          Toggle fullscreen
        </button>
      </header>
      {fullscreenError && <p role="status">{fullscreenError}</p>}
      {status && (
        <p className="display-status" role="status">
          {status}
        </p>
      )}
      <h1 aria-live="polite">{view ? messages[view.state] : "Welcome"}</h1>
      {view && view.lines.length > 0 && (
        <div className="customer-items">
          {view.lines.map((line, i) => (
            <div key={i}>
              <div>
                <strong>{line.name}</strong>
                <p>
                  {line.quantity} {line.unit}
                  {line.price !== undefined &&
                    " × " + view.currency + " " + line.price}
                </p>
                {line.discount !== undefined && <p>Discount {line.discount}</p>}
              </div>
              {line.net !== undefined && (
                <strong>
                  {view.currency} {line.net}
                </strong>
              )}
            </div>
          ))}
        </div>
      )}
      {view?.total !== undefined && (
        <aside>
          {view.subtotal !== undefined && (
            <p>
              Subtotal{" "}
              <span>
                {view.currency} {view.subtotal}
              </span>
            </p>
          )}
          {view.discount !== undefined && (
            <p>
              Discount{" "}
              <span>
                {view.currency} {view.discount}
              </span>
            </p>
          )}
          <p className="display-total">
            Total{" "}
            <span>
              {view.currency} {view.total}
            </span>
          </p>
          {view.state === "completed" && (
            <>
              <p>
                Amount paid{" "}
                <span>
                  {view.currency} {view.paid}
                </span>
              </p>
              <p>
                Cash change{" "}
                <span>
                  {view.currency} {view.change}
                </span>
              </p>
              {!/^0(?:\.0+)?$/.test(view.outstanding ?? "") && (
                <p>
                  Outstanding{" "}
                  <span>
                    {view.currency} {view.outstanding}
                  </span>
                </p>
              )}
            </>
          )}
        </aside>
      )}
    </main>
  );
}
