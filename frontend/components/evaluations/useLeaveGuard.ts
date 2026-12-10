"use client";

import { useEffect, useRef } from "react";
import { useRouter } from "next/navigation";
import { useToast } from "@/contexts/ToastContext";

/** Giờ:phút kiểu Việt Nam cho dòng "Đã lưu lúc…". */
export const timeOf = (date: Date) => date.toLocaleTimeString("vi-VN", { hour: "2-digit", minute: "2-digit" });

/**
 * Cảnh báo rời trang khi chưa lưu: `beforeunload` khi đóng tab; click `<a>` trong ứng dụng chặn ở pha capture
 * (trước khi Next.js điều hướng) rồi hỏi bằng hộp xác nhận của ứng dụng. Không bắt được `router.push` hay nút Back.
 */
export function useLeaveGuard(dirty: boolean, title: string, message: string) {
  const textRef = useRef({ title, message });
  textRef.current = { title, message };
  const dirtyRef = useRef(dirty);
  dirtyRef.current = dirty;
  const { confirm } = useToast();
  const router = useRouter();
  const confirmRef = useRef(confirm);
  confirmRef.current = confirm;
  const routerRef = useRef(router);
  routerRef.current = router;

  useEffect(() => {
    const onBeforeUnload = (e: BeforeUnloadEvent) => {
      if (!dirtyRef.current) return;
      e.preventDefault();
      e.returnValue = "";
    };
    const onClick = (e: MouseEvent) => {
      if (!dirtyRef.current || e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
      const anchor = (e.target as Element | null)?.closest?.("a[href]") as HTMLAnchorElement | null;
      if (!anchor || (anchor.target && anchor.target !== "_self") || anchor.hasAttribute("download")) return;
      const url = new URL(anchor.href, window.location.href);
      // Liên kết ra ngoài ứng dụng tải lại toàn trang → đã có beforeunload; liên kết cùng trang (#mục) không rời phiếu.
      if (url.origin !== window.location.origin) return;
      if (url.pathname === window.location.pathname && url.search === window.location.search) return;
      e.preventDefault();
      e.stopPropagation();
      const target = url.pathname + url.search + url.hash;
      confirmRef.current({
        title: textRef.current.title,
        message: textRef.current.message,
        confirmText: "Rời trang",
        cancelText: "Ở lại",
        onConfirm: () => {
          dirtyRef.current = false;
          routerRef.current.push(target);
        },
      });
    };
    window.addEventListener("beforeunload", onBeforeUnload);
    document.addEventListener("click", onClick, true);
    return () => {
      window.removeEventListener("beforeunload", onBeforeUnload);
      document.removeEventListener("click", onClick, true);
    };
  }, []);
}
