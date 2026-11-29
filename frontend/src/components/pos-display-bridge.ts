"use client";

import { useEffect, useRef, useState } from "react";
import { api, type Session } from "@/lib/api/identity";
import {
  capability,
  heartbeatMs,
  readMessage,
  sanitizeDisplay,
  type DisplayMessage,
  type DisplayView,
} from "@/lib/customer-display";

type Cashier = {
  id: string;
  transaction: string;
  revision: number;
  sequence: number;
  channel: BroadcastChannel;
  capability: string;
  receiver: string | null;
  receiverSequence: number;
  window: Window | null;
  view: DisplayView;
};

export function useCustomerDisplay(
  view: DisplayView,
  transaction: string,
  context: string,
) {
  const bridge = useRef<Cashier | null>(null);
  const [notice, setNotice] = useState("");
  useEffect(() => {
    if (
      typeof BroadcastChannel === "undefined" ||
      !globalThis.crypto?.randomUUID
    )
      return;
    let cashier: Cashier | undefined;
    let active = true;
    let verified = false;
    let revoked = false;
    let checking = false;
    const send = (type: DisplayMessage["type"], includeView = false) => {
      if (!cashier?.receiver) return;
      const { id, receiver, transaction, revision, sequence, view } = cashier;
      cashier.sequence++;
      cashier.channel.postMessage({
        version: 1,
        checkout: id,
        transaction,
        sender: id,
        receiver,
        revision,
        sequence: sequence + 1,
        type,
        ...(includeView ? { view } : {}),
      } satisfies DisplayMessage);
    };
    const snapshot = () => {
      if (cashier)
        send(
          cashier.view.state === "completed" ? "COMPLETION" : "SNAPSHOT",
          true,
        );
    };
    const handshake = (event: MessageEvent) => {
      if (
        revoked ||
        !cashier?.window ||
        event.origin !== location.origin ||
        event.source !== cashier.window ||
        event.data !== "conex360-display-request-v1"
      )
        return;
      cashier.window.postMessage(
        {
          type: "conex360-display-pair-v1",
          capability: cashier.capability,
          checkout: cashier.id,
        },
        location.origin,
      );
    };
    const receive = (event: MessageEvent) => {
      if (!cashier || revoked) return;
      const msg = readMessage(event.data, cashier.id, cashier.id);
      if (!msg || msg.sender === cashier.id) return;
      if (
        msg.type === "SNAPSHOT_REQUEST" &&
        (msg.sender !== cashier.receiver ||
          msg.sequence > cashier.receiverSequence)
      ) {
        cashier.receiver = msg.sender;
        cashier.receiverSequence = msg.sequence;
        if (verified) snapshot();
        else void verify();
      } else if (
        msg.type === "ACK" &&
        msg.sender === cashier.receiver &&
        msg.transaction === cashier.transaction &&
        msg.revision === cashier.revision &&
        msg.sequence > cashier.receiverSequence
      ) {
        cashier.receiverSequence = msg.sequence;
      }
    };
    const init = (e: Event) => {
      const details = (
        e as CustomEvent<{ view: DisplayView; transaction: string }>
      ).detail;
      const clean = sanitizeDisplay(details.view, location.origin);
      if (!clean || !details.transaction || revoked) return;
      if (!cashier) {
        const raw = capability();
        const channel = new BroadcastChannel("conex360-display-v1:" + raw);
        const id = crypto.randomUUID();
        cashier = {
          id,
          capability: raw,
          transaction: details.transaction,
          revision: 1,
          sequence: 0,
          channel,
          receiver: null,
          receiverSequence: 0,
          window: null,
          view: clean,
        };
        bridge.current = cashier;
        channel.onmessage = receive;
        return;
      }
      if (cashier.transaction !== details.transaction) {
        send("CLEAR");
        cashier.transaction = details.transaction;
      }
      cashier.view = clean;
      cashier.revision++;
      if (verified) snapshot();
    };
    const clear = () => send("CLEAR");
    const verify = async () => {
      if (!cashier?.window || cashier.window.closed || checking || revoked)
        return;
      checking = true;
      try {
        const session = await api<Session>("/auth/session");
        if (!active) return;
        if (
          session.contextVersion !== context ||
          session.user.mustChangePassword
        ) {
          clear();
          revoked = true;
          return;
        }
        const recovering = !verified;
        verified = true;
        if (recovering) snapshot();
        else send("HEARTBEAT");
      } catch (e) {
        if (!active) return;
        verified = false;
        if (
          e instanceof Error &&
          "status" in e &&
          (e.status === 401 || e.status === 403)
        ) {
          clear();
          revoked = true;
        }
      } finally {
        checking = false;
      }
    };
    const timer = window.setInterval(() => void verify(), heartbeatMs);
    const target = updates.current;
    target.addEventListener("update", init);
    window.addEventListener("message", handshake);
    window.addEventListener("pagehide", clear);
    return () => {
      active = false;
      clear();
      cashier?.channel.close();
      bridge.current = null;
      window.clearInterval(timer);
      target.removeEventListener("update", init);
      window.removeEventListener("message", handshake);
      window.removeEventListener("pagehide", clear);
    };
  }, [context]);
  const updates = useRef(new EventTarget());
  useEffect(() => {
    updates.current.dispatchEvent(
      new CustomEvent("update", { detail: { view, transaction } }),
    );
  }, [view, transaction]);

  function open() {
    const cashier = bridge.current;
    if (!cashier)
      return setNotice("This browser does not support the customer display.");
    if (cashier.window && !cashier.window.closed) {
      cashier.window.focus();
      return;
    }
    cashier.window = window.open(
      "/pos/customer-display",
      "_blank",
      "popup,width=960,height=720",
    );
    cashier.receiver = null;
    cashier.receiverSequence = 0;
    setNotice(
      cashier.window
        ? "Move the customer display to the second monitor."
        : "Allow pop-ups for this site, then try again.",
    );
  }

  return { open, notice };
}
