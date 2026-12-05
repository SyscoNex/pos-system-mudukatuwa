import type { Metadata } from "next";
import "./globals.css";
import "./auth.css";
import "./pos.css";
import "./reports.css";

export const metadata: Metadata = {
  title: "Conex360 · Your business, connected",
  description:
    "A thoughtful foundation for your stock, production and point of sale. Built by SysConex.",
  icons: { icon: "/favicon.svg" },
};

export default function RootLayout({
  children,
}: Readonly<{ children: React.ReactNode }>) {
  return (
    <html lang="en">
      <body>{children}</body>
    </html>
  );
}
