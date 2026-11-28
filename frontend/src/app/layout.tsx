import type { Metadata } from "next";
import { Providers } from "./providers";
import "./globals.css";


export const metadata: Metadata = {
  icons: { icon: "/favicon.svg" },
  title: "NexusOMS | Procurement",
  description: "Quản lý yêu cầu mua và đơn đặt hàng.",
};

export default function RootLayout({ children }: LayoutProps<"/">) {
  return <html lang="vi" suppressHydrationWarning><body suppressHydrationWarning><Providers>{children}</Providers></body></html>;
}
