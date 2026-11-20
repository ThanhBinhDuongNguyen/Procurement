import type { Metadata } from "next";
import { Geist } from "next/font/google";
import { Providers } from "./providers";
import "./globals.css";

const geist = Geist({ variable: "--font-geist", subsets: ["latin", "vietnamese"] });

export const metadata: Metadata = {
  title: "NexusOMS | Procurement",
  description: "Quản lý yêu cầu mua và đơn đặt hàng.",
};

export default function RootLayout({ children }: LayoutProps<"/">) {
  return <html lang="vi" className={geist.variable}><body><Providers>{children}</Providers></body></html>;
}
