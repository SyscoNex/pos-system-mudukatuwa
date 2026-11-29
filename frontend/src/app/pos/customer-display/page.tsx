import { CustomerDisplay } from "@/components/customer-display";
export const dynamic = "force-dynamic";
export const revalidate = 0;

export default function Page() {
  return <CustomerDisplay />;
}
