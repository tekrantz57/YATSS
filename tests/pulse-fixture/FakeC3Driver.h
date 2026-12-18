#pragma once

// Exercise the actual C3 adapter with deterministic GPIO failures and an idle RMT.
#define YATSS_C3_HOST_TEST
#define IRAM_ATTR
using gpio_num_t = int;
using rmt_channel_handle_t = void*;
using rmt_encoder_handle_t = void*;
using rmt_symbol_word_t = FakeSymbol;
using portMUX_TYPE = int;
constexpr int portMUX_INITIALIZER_UNLOCKED = 0;
constexpr int ESP_OK = 0, RMT_CLK_SRC_DEFAULT = 0, OUTPUT = 1, HIGH = 1, LOW = 0;
inline void portENTER_CRITICAL(int*) {}
inline void portEXIT_CRITICAL(int*) {}
inline void portENTER_CRITICAL_ISR(int*) {}
inline void portEXIT_CRITICAL_ISR(int*) {}
inline void pinMode(int, int) {}
inline void digitalWrite(int, int) {}
inline int holdCall = 0, failCall = 0, reports = 0;
inline int gpio_hold_en(int) { return ++holdCall == failCall ? -1 : ESP_OK; }
inline int gpio_hold_dis(int) { return ++holdCall == failCall ? -1 : ESP_OK; }
struct FakeSerial {
  void printf(const char*, unsigned, const char*, int error) { assert(error == -1); ++reports; }
};
inline FakeSerial Serial;
struct rmt_tx_done_event_data_t {};
struct rmt_copy_encoder_config_t {};
struct rmt_tx_event_callbacks_t {
  bool (*on_trans_done)(void*, const rmt_tx_done_event_data_t*, void*);
};
struct rmt_tx_channel_config_t {
  int gpio_num, clk_src, resolution_hz, mem_block_symbols, trans_queue_depth;
  struct { bool init_level; } flags;
};
struct rmt_transmit_config_t {
  struct { bool eot_level, queue_nonblocking; } flags;
};
inline int rmt_new_tx_channel(rmt_tx_channel_config_t*, void**) { return ESP_OK; }
inline int rmt_new_copy_encoder(rmt_copy_encoder_config_t*, void**) { return ESP_OK; }
inline int rmt_tx_register_event_callbacks(void*, rmt_tx_event_callbacks_t*, void*) { return ESP_OK; }
inline int rmt_enable(void*) { return ESP_OK; }
inline int rmt_disable(void*) { return ESP_OK; }
inline int rmt_del_channel(void*) { return ESP_OK; }
inline int rmt_del_encoder(void*) { return ESP_OK; }
inline int rmt_transmit(void*, void*, void*, size_t, rmt_transmit_config_t*) { return ESP_OK; }
inline int rmt_tx_wait_all_done(void*, int) { return ESP_OK; }
