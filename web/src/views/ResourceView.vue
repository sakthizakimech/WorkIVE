<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import ResourcePage from '@/components/ResourcePage.vue'
import { resources } from '@/resources/registry'

/** Route-level wrapper: renders the ResourceConfig named in the route's meta.resource. */
const route = useRoute()
const config = computed(() => resources[route.meta.resource as string])
</script>

<template>
  <ResourcePage v-if="config" :config="config" />
</template>
